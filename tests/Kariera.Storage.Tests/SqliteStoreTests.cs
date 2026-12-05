using System.Security.Cryptography;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Kariera.Storage.Tests;

public class SqliteStoreTests : IDisposable
{
    private readonly TempDb _db = new();
    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Persists_across_instances()
    {
        using (var s = _db.Open()) await s.SaveAsync("facts", "f1", Samples.Fact);
        using var s2 = _db.Open();
        (await s2.GetAsync<Fact>("facts", "f1")).ShouldBe(Samples.Fact);
    }

    [Fact]
    public async Task Plaintext_is_not_on_disk()
    {
        using (var s = _db.Open()) await s.SaveAsync("sources", "s1", Samples.Source);
        SqliteConnection.ClearAllPools();
        var bytes = string.Concat(Directory.GetFiles(_db.Dir).Where(f => !f.EndsWith(".key")).Select(f => System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(f))));
        bytes.ShouldNotContain("Testowy");
        bytes.ShouldNotContain("UDT");
    }

    [Fact]
    public async Task Nonce_is_fresh_per_write()
    {
        using var s = _db.Open();
        await s.SaveAsync("c", "1", "same");
        var first = Raw("SELECT nonce, ciphertext FROM documents");
        await s.SaveAsync("c", "1", "same");
        var second = Raw("SELECT nonce, ciphertext FROM documents");
        second.Nonce.ShouldNotBe(first.Nonce);
        second.Data.ShouldNotBe(first.Data);
    }

    [Fact]
    public async Task Modified_ciphertext_is_detected()
    {
        using var s = _db.Open();
        await s.SaveAsync("facts", "f1", Samples.Fact);
        Exec("UPDATE documents SET ciphertext = x'00' || substr(ciphertext, 2)");
        await Should.ThrowAsync<StorageTamperedException>(() => s.GetAsync<Fact>("facts", "f1"));
        await Should.ThrowAsync<StorageTamperedException>(() => s.ListAsync<Fact>("facts"));
    }

    [Fact]
    public async Task Row_moved_to_another_record_id_is_detected()
    {
        using var s = _db.Open();
        await s.SaveAsync("facts", "f1", Samples.Fact);
        Exec("UPDATE documents SET id = 'f2'");
        await Should.ThrowAsync<StorageTamperedException>(() => s.GetAsync<Fact>("facts", "f2"));
    }

    [Fact]
    public async Task Missing_key_file_with_data_fails_clearly()
    {
        using (var s = _db.Open()) await s.SaveAsync("c", "1", "x");
        File.Delete(_db.Path + ".key");
        using var s2 = _db.Open();
        await Should.ThrowAsync<StorageKeyMissingException>(() => s2.GetAsync<string>("c", "1"));
    }

    [Fact]
    public async Task Wipe_destroys_key_and_database_and_old_copy_is_unreadable()
    {
        using var s = _db.Open();
        await s.SaveAsync("facts", "f1", Samples.Fact);
        SqliteConnection.ClearAllPools();
        var copyDir = Directory.CreateTempSubdirectory("kariera-copy-").FullName;
        try
        {
            var copy = Path.Combine(copyDir, "copy.db");
            File.Copy(_db.Path, copy);
            var keyBytes = File.ReadAllBytes(_db.Path + ".key");

            await s.WipeAsync();

            File.Exists(_db.Path).ShouldBeFalse();
            File.Exists(_db.Path + ".key").ShouldBeFalse();
            File.Exists(_db.Path + "-wal").ShouldBeFalse();
            (await s.ListAsync<Fact>("facts")).ShouldBeEmpty();

            // The copy has no key beside it: it cannot be opened...
            using var orphan = new SqliteKarieraStore(copy, new FileKeyProtector());
            await Should.ThrowAsync<StorageKeyMissingException>(() => orphan.GetAsync<Fact>("facts", "f1"));
            // ...and even the old key bytes are not what the wiped store uses now.
            await s.SaveAsync("facts", "f1", Samples.Fact);
            File.ReadAllBytes(_db.Path + ".key").ShouldNotBe(keyBytes);
            File.WriteAllBytes(copy + ".key", File.ReadAllBytes(_db.Path + ".key"));
            using var withNewKey = new SqliteKarieraStore(copy, new FileKeyProtector());
            await Should.ThrowAsync<StorageTamperedException>(() => withNewKey.GetAsync<Fact>("facts", "f1"));
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(copyDir, true); }
    }

    [Fact]
    public async Task Migrations_are_recorded_and_idempotent()
    {
        using (var s = _db.Open()) await s.SaveAsync("c", "1", 1);
        using (var s = _db.Open()) await s.SaveAsync("c", "2", 2);
        Raw("SELECT COUNT(*), 0 FROM schema_migrations", scalar: true).Count.ShouldBe(Migrations.All.Length);
    }

    [Fact]
    public async Task Database_from_newer_schema_is_refused()
    {
        using (var s = _db.Open()) await s.SaveAsync("c", "1", 1);
        Exec("INSERT INTO schema_migrations (version, applied_at) VALUES (999, 'x')");
        using var s2 = _db.Open();
        await Should.ThrowAsync<InvalidOperationException>(() => s2.GetAsync<int>("c", "1"));
    }

    [Fact]
    public async Task Uses_wal_journal()
    {
        using var s = _db.Open();
        await s.SaveAsync("c", "1", 1);
        using var c = new SqliteConnection($"Data Source={_db.Path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode";
        ((string)cmd.ExecuteScalar()!).ShouldBe("wal");
    }

    [Fact]
    public async Task Two_instances_on_same_file_write_concurrently()
    {
        using var a = _db.Open();
        using var b = _db.Open();
        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => (i % 2 == 0 ? a : b).SaveAsync("n", $"k{i:00}", i)));
        (await a.ListAsync<int>("n")).Count.ShouldBe(40);
    }

    [Fact]
    public async Task Key_file_has_restrictive_permissions()
    {
        if (OperatingSystem.IsWindows()) return;
        using var s = _db.Open();
        await s.SaveAsync("c", "1", 1);
        File.GetUnixFileMode(_db.Path + ".key").ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Fact]
    public async Task Di_extension_registers_store()
    {
        var services = new MiniServices();
        services.AddKarieraStorage(_db.Path, new FileKeyProtector());
        var sp = new MiniProvider(services);
        var store = sp.GetRequiredService<IKarieraStore>();
        store.ShouldBeSameAs(sp.GetRequiredService<SqliteKarieraStore>());
        await store.SaveAsync("c", "1", "v");
        (await store.GetAsync<string>("c", "1")).ShouldBe("v");
    }

    [Fact]
    public void FileKeyProtector_round_trips_and_rejects_tampering()
    {
        var p = new FileKeyProtector();
        var key = RandomNumberGenerator.GetBytes(32);
        var wrapped = p.Protect(key);
        wrapped.ShouldNotBe(key);
        p.Unprotect(wrapped).ShouldBe(key);
        wrapped[^1] ^= 1;
        Should.Throw<CryptographicException>(() => p.Unprotect(wrapped));
        Should.Throw<CryptographicException>(() => new FileKeyProtector(RandomNumberGenerator.GetBytes(32)).Unprotect(p.Protect(key)));
    }

    [Fact]
    public void DpapiKeyProtector_is_guarded_off_windows()
    {
        if (OperatingSystem.IsWindows())
        {
            var p = new DpapiKeyProtector();
            var key = RandomNumberGenerator.GetBytes(32);
            p.Unprotect(p.Protect(key)).ShouldBe(key);
        }
        else Should.Throw<PlatformNotSupportedException>(() => new DpapiKeyProtector().Protect([1]));
    }

    private (byte[] Nonce, byte[] Data, int Count) Raw(string sql, bool scalar = false)
    {
        SqliteConnection.ClearAllPools();
        using var c = new SqliteConnection($"Data Source={_db.Path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        r.Read();
        return scalar ? ([], [], r.GetInt32(0)) : ((byte[])r[0], (byte[])r[1], 0);
    }

    private void Exec(string sql)
    {
        using var c = new SqliteConnection($"Data Source={_db.Path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}

/// <summary>Just enough of a container to resolve singletons without the full DI package.</summary>
internal sealed class MiniServices : List<ServiceDescriptor>, IServiceCollection { }

internal sealed class MiniProvider(IList<ServiceDescriptor> services) : IServiceProvider
{
    private readonly Dictionary<Type, object> _singletons = [];

    public object? GetService(Type type)
    {
        if (_singletons.TryGetValue(type, out var existing)) return existing;
        var d = services.LastOrDefault(x => x.ServiceType == type);
        if (d is null) return null;
        var instance = d.ImplementationInstance
            ?? d.ImplementationFactory?.Invoke(this)
            ?? Activator.CreateInstance(d.ImplementationType!)!;
        return _singletons[type] = instance;
    }
}
