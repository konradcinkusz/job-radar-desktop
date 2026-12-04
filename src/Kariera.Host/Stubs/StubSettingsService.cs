using System.Text;
using System.Text.Json;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: criteria and consent in memory; the export is a small JSON file with a format marker.</summary>
internal sealed class StubSettingsService(DemoData demo, IClock clock) : ISettingsService, IStubResettable
{
    private const string Format = "kariera-export";
    private readonly object _gate = new();
    private SearchCriteria _criteria = demo.Criteria;
    private ConsentDto _consent = new(false, null);

    public Task<SearchCriteria> GetCriteriaAsync(CancellationToken ct = default) { lock (_gate) return Task.FromResult(_criteria); }

    public Task<SearchCriteria> SaveCriteriaAsync(SearchCriteria criteria, CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult(_criteria = criteria);
    }

    public Task<ConsentDto> GetConsentAsync(CancellationToken ct = default) { lock (_gate) return Task.FromResult(_consent); }

    public Task<ConsentDto> SetConsentAsync(bool aiProcessing, CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult(_consent = new ConsentDto(aiProcessing, aiProcessing ? clock.UtcNow : null));
    }

    public Task<FileDownload> ExportAsync(string passphrase, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(passphrase)) throw ApiException.Invalid(ErrorCodes.InputMissing, "passphrase");
        SearchCriteria criteria;
        lock (_gate) criteria = _criteria;
        var json = JsonSerializer.Serialize(new { format = Format, version = 1, stub = true, criteria }, JsonSerializerOptions.Web);
        return Task.FromResult(new FileDownload(HostText.Get("export.fileName"), "application/json", Encoding.UTF8.GetBytes(json)));
    }

    public Task<ImportResultDto> ImportAsync(byte[] content, string passphrase, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(passphrase)) throw ApiException.Invalid(ErrorCodes.InputMissing, "passphrase");
        try
        {
            using var doc = JsonDocument.Parse(content);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("format", out var f) || f.GetString() != Format)
                throw ApiException.Invalid(ErrorCodes.ImportInvalid);
            if (doc.RootElement.TryGetProperty("criteria", out var c))
            {
                var imported = c.Deserialize<SearchCriteria>(JsonSerializerOptions.Web);
                if (imported is not null) lock (_gate) _criteria = imported;
            }
            return Task.FromResult(new ImportResultDto(1));
        }
        catch (JsonException) { throw ApiException.Invalid(ErrorCodes.ImportInvalid); }
    }

    public void Reset() { lock (_gate) { _criteria = demo.Criteria; _consent = new ConsentDto(false, null); } }
}
