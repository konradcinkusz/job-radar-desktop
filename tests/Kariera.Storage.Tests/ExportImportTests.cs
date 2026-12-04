using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Storage.Tests;

public class ExportImportTests : IDisposable
{
    private readonly TempDb _src = new(), _dst = new();
    public void Dispose() { _src.Dispose(); _dst.Dispose(); }

    [Fact]
    public async Task Export_import_round_trip_into_a_fresh_store()
    {
        using var a = _src.Open();
        await a.SaveAsync("facts", "f1", Samples.Fact);
        await a.SaveAsync("offers", "o1", Samples.Offer);
        var blob = await a.ExportAsync("correct horse battery");

        using var b = _dst.Open();
        await b.ImportAsync(blob, "correct horse battery");
        (await b.GetAsync<Fact>("facts", "f1")).ShouldBe(Samples.Fact);
        (await b.GetAsync<Offer>("offers", "o1")).ShouldBe(Samples.Offer);
    }

    [Fact]
    public async Task Export_contains_no_plaintext_and_has_versioned_header()
    {
        using var a = _src.Open();
        await a.SaveAsync("sources", "s1", Samples.Source);
        var blob = await a.ExportAsync("pw");
        System.Text.Encoding.Latin1.GetString(blob).ShouldNotContain("Testowy");
        blob[..4].ShouldBe("KRXP"u8.ToArray());
        blob[4].ShouldBe((byte)1);
        System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(blob.AsSpan(5)).ShouldBeGreaterThanOrEqualTo(600_000);
    }

    [Fact]
    public async Task Wrong_passphrase_throws_clear_exception_and_imports_nothing()
    {
        using var a = _src.Open();
        await a.SaveAsync("facts", "f1", Samples.Fact);
        var blob = await a.ExportAsync("right");
        using var b = _dst.Open();
        await Should.ThrowAsync<WrongPassphraseException>(() => b.ImportAsync(blob, "wrong"));
        (await b.ListAsync<Fact>("facts")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Modified_export_is_rejected()
    {
        using var a = _src.Open();
        await a.SaveAsync("facts", "f1", Samples.Fact);
        var blob = await a.ExportAsync("pw");
        blob[40] ^= 1;
        using var b = _dst.Open();
        await Should.ThrowAsync<WrongPassphraseException>(() => b.ImportAsync(blob, "pw"));
        blob[40] ^= 1;
        blob[8] ^= 1; // header (iterations) is authenticated
        await Should.ThrowAsync<Exception>(() => b.ImportAsync(blob, "pw"));
    }

    [Fact]
    public async Task Garbage_and_empty_passphrase_are_rejected()
    {
        using var b = _dst.Open();
        await Should.ThrowAsync<InvalidDataException>(() => b.ImportAsync(new byte[100], "pw"));
        await Should.ThrowAsync<ArgumentException>(() => b.ExportAsync(""));
    }

    [Fact]
    public async Task Import_survives_wipe_of_the_source()
    {
        using var a = _src.Open();
        await a.SaveAsync("facts", "f1", Samples.Fact);
        var blob = await a.ExportAsync("pw");
        await a.WipeAsync();
        using var b = _dst.Open();
        await b.ImportAsync(blob, "pw");
        (await b.ListAsync<Fact>("facts")).Count.ShouldBe(1);
    }
}
