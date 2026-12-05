using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kariera.Core.Abstractions;
using Microsoft.Data.Sqlite;

namespace Kariera.Storage;

/// <summary>
/// SQLite-backed <see cref="IKarieraStore"/>. Every document is JSON (Web defaults) sealed with AES-GCM under a random
/// per-write nonce; the associated data is "collection/id", so a row moved to another record fails authentication.
/// The data key is generated once, wrapped by an <see cref="IKeyProtector"/> and kept in "&lt;path&gt;.key".
/// Each operation opens its own connection (WAL, busy timeout), so the store is safe for concurrent use.
/// </summary>
public sealed class SqliteKarieraStore : IKarieraStore, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string _dbPath;
    private readonly string _keyPath;
    private readonly IKeyProtector _protector;
    private readonly IClock _clock;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _init = new(1, 1);
    private readonly ReaderWriterLockSlim _wipeGate = new();
    private byte[]? _key;
    private bool _migrated;

    public SqliteKarieraStore(string path, IKeyProtector protector, IClock? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(protector);
        _dbPath = Path.GetFullPath(path);
        _keyPath = _dbPath + ".key";
        _protector = protector;
        _clock = clock ?? new SystemClock();
        _connectionString = new SqliteConnectionStringBuilder { DataSource = _dbPath, Pooling = false, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
        Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);
    }

    public string KeyPath => _keyPath;

    public async Task SaveAsync<T>(string collection, string id, T value, CancellationToken ct = default)
    {
        Validate(collection, id);
        var json = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        await Run(ct, (c, key) =>
        {
            var (nonce, ct2) = Seal(key, collection, id, json);
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO documents (collection, id, nonce, ciphertext) VALUES ($c, $i, $n, $d) ON CONFLICT(collection, id) DO UPDATE SET nonce = $n, ciphertext = $d";
            cmd.Parameters.AddWithValue("$c", collection);
            cmd.Parameters.AddWithValue("$i", id);
            cmd.Parameters.AddWithValue("$n", nonce);
            cmd.Parameters.AddWithValue("$d", ct2);
            cmd.ExecuteNonQuery();
            return 0;
        });
    }

    public Task<T?> GetAsync<T>(string collection, string id, CancellationToken ct = default)
    {
        Validate(collection, id);
        return Run(ct, (c, key) =>
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT nonce, ciphertext FROM documents WHERE collection = $c AND id = $i";
            cmd.Parameters.AddWithValue("$c", collection);
            cmd.Parameters.AddWithValue("$i", id);
            using var r = cmd.ExecuteReader();
            return r.Read() ? JsonSerializer.Deserialize<T>(Open(key, collection, id, Blob(r, 0), Blob(r, 1)), Json) : default;
        });
    }

    public Task<IReadOnlyList<T>> ListAsync<T>(string collection, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return Run<IReadOnlyList<T>>(ct, (c, key) =>
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT id, nonce, ciphertext FROM documents WHERE collection = $c";
            cmd.Parameters.AddWithValue("$c", collection);
            var rows = new List<(string Id, T Value)>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetString(0);
                rows.Add((id, JsonSerializer.Deserialize<T>(Open(key, collection, id, Blob(r, 1), Blob(r, 2)), Json)!));
            }
            return rows.OrderBy(x => x.Id, StringComparer.Ordinal).Select(x => x.Value).ToList();
        });
    }

    public Task DeleteAsync(string collection, string id, CancellationToken ct = default)
    {
        Validate(collection, id);
        return Run(ct, (c, _) =>
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM documents WHERE collection = $c AND id = $i";
            cmd.Parameters.AddWithValue("$c", collection);
            cmd.Parameters.AddWithValue("$i", id);
            cmd.ExecuteNonQuery();
            return 0;
        });
    }

    /// <summary>Overwrites and deletes the key file, then deletes the database (and its WAL/SHM files). Later use starts an empty store with a new key.</summary>
    public async Task WipeAsync(CancellationToken ct = default)
    {
        await _init.WaitAsync(ct);
        _wipeGate.EnterWriteLock();
        try
        {
            if (_key is not null) CryptographicOperations.ZeroMemory(_key);
            _key = null;
            _migrated = false;
            SqliteConnection.ClearAllPools();
            ShredFile(_keyPath);
            foreach (var f in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm", _dbPath + "-journal" }) ShredFile(f);
        }
        finally { _wipeGate.ExitWriteLock(); _init.Release(); }
    }

    /// <summary>Encrypted export of every document under a user passphrase (PBKDF2-SHA256, AES-GCM, versioned header).</summary>
    public Task<byte[]> ExportAsync(string passphrase, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            var plain = Run(ct, (c, key) =>
            {
                var data = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT collection, id, nonce, ciphertext FROM documents";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    string col = r.GetString(0), id = r.GetString(1);
                    if (!data.TryGetValue(col, out var d)) data[col] = d = new(StringComparer.Ordinal);
                    d[id] = Encoding.UTF8.GetString(Open(key, col, id, Blob(r, 2), Blob(r, 3)));
                }
                return data;
            }).GetAwaiter().GetResult();
            return Export.Seal(plain, passphrase);
        }, ct);

    /// <summary>Imports an export made by <see cref="ExportAsync"/>: documents are merged (same collection and id are overwritten) in one transaction. Throws <see cref="WrongPassphraseException"/> on a wrong passphrase.</summary>
    public Task ImportAsync(byte[] export, string passphrase, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            var data = Export.Open(export, passphrase);
            foreach (var (col, docs) in data)
            {
                ArgumentNullException.ThrowIfNull(col);
                foreach (var (id, json) in docs) { Validate(col, id); JsonDocument.Parse(json).Dispose(); }
            }
            return Run(ct, (c, key) =>
            {
                using var tx = c.BeginTransaction();
                foreach (var (col, docs) in data)
                    foreach (var (id, json) in docs)
                    {
                        var (nonce, ctext) = Seal(key, col, id, Encoding.UTF8.GetBytes(json));
                        using var cmd = c.CreateCommand();
                        cmd.Transaction = tx;
                        cmd.CommandText = "INSERT INTO documents (collection, id, nonce, ciphertext) VALUES ($c, $i, $n, $d) ON CONFLICT(collection, id) DO UPDATE SET nonce = $n, ciphertext = $d";
                        cmd.Parameters.AddWithValue("$c", col);
                        cmd.Parameters.AddWithValue("$i", id);
                        cmd.Parameters.AddWithValue("$n", nonce);
                        cmd.Parameters.AddWithValue("$d", ctext);
                        cmd.ExecuteNonQuery();
                    }
                tx.Commit();
                return 0;
            });
        }, ct);

    public void Dispose() { _init.Dispose(); _wipeGate.Dispose(); }

    private static void Validate(string collection, string id)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(id);
    }

    private async Task<TResult> Run<TResult>(CancellationToken ct, Func<SqliteConnection, byte[], TResult> work)
    {
        ct.ThrowIfCancellationRequested();
        while (true)
        {
            await EnsureReady(ct);
            _wipeGate.EnterReadLock();
            try
            {
                var key = _key;
                if (key is null || !_migrated) continue; // a wipe slipped in between; initialise again
                using var c = OpenConnection();
                return work(c, key);
            }
            finally { _wipeGate.ExitReadLock(); }
        }
    }

    private SqliteConnection OpenConnection()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        using var p = c.CreateCommand();
        p.CommandText = "PRAGMA busy_timeout = 10000; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA secure_delete = ON;";
        p.ExecuteNonQuery();
        return c;
    }

    private async Task EnsureReady(CancellationToken ct)
    {
        if (_key is not null && _migrated) return;
        await _init.WaitAsync(ct);
        try
        {
            _key ??= LoadOrCreateKey();
            if (!_migrated)
            {
                using var c = OpenConnection();
                Migrations.Apply(c, _clock.UtcNow);
                _migrated = true;
            }
        }
        finally { _init.Release(); }
    }

    private byte[] LoadOrCreateKey()
    {
        if (File.Exists(_keyPath)) return _protector.Unprotect(File.ReadAllBytes(_keyPath));
        if (File.Exists(_dbPath) && new FileInfo(_dbPath).Length > 0 && HasDocuments())
            throw new StorageKeyMissingException("The data key file is missing; existing data cannot be decrypted.");
        var key = RandomNumberGenerator.GetBytes(32);
        var tmp = _keyPath + ".tmp";
        var opts = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) opts.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var fs = new FileStream(tmp, opts))
            fs.Write(_protector.Protect(key));
        File.Move(tmp, _keyPath, overwrite: true);
        return key;
    }

    private bool HasDocuments()
    {
        try
        {
            using var c = OpenConnection();
            using var q = c.CreateCommand();
            q.CommandText = "SELECT EXISTS (SELECT 1 FROM documents)";
            return Convert.ToInt32(q.ExecuteScalar()) == 1;
        }
        catch (SqliteException) { return false; }
    }

    private static (byte[] Nonce, byte[] Data) Seal(byte[] key, string collection, string id, byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var data = new byte[plain.Length + 16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, data.AsSpan(0, plain.Length), data.AsSpan(plain.Length, 16), Aad(collection, id));
        return (nonce, data);
    }

    private static byte[] Open(byte[] key, string collection, string id, byte[] nonce, byte[] data)
    {
        try
        {
            if (nonce.Length != 12 || data.Length < 16) throw new CryptographicException("Malformed record.");
            var plain = new byte[data.Length - 16];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, data.AsSpan(0, plain.Length), data.AsSpan(plain.Length, 16), plain, Aad(collection, id));
            return plain;
        }
        catch (CryptographicException e)
        {
            throw new StorageTamperedException($"Record '{collection}/{id}' failed authentication.", e);
        }
    }

    private static byte[] Blob(SqliteDataReader r, int i) =>
        r[i] as byte[] ?? throw new StorageTamperedException("A stored record has an unexpected column type.");

    private static byte[] Aad(string collection, string id) => Encoding.UTF8.GetBytes(collection + "/" + id);

    private static void ShredFile(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            var len = new FileInfo(path).Length;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write))
            {
                var buf = new byte[8192];
                for (long done = 0; done < len; done += buf.Length)
                {
                    RandomNumberGenerator.Fill(buf);
                    fs.Write(buf, 0, (int)Math.Min(buf.Length, len - done));
                }
                fs.Flush(true);
            }
        }
        catch (IOException) { /* best effort; deletion below still removes the file */ }
        File.Delete(path);
    }
}
