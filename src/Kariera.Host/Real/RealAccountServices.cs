using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Gateway.Client;
using Kariera.Host.Composition;
using Kariera.Signing;
using Kariera.Host.Services;
using Kariera.Offers.Identity;
using Kariera.Profile.Facts;
using Kariera.Storage;
using Kariera.Tracking;

namespace Kariera.Host.Real;

/// <summary>Licence activation against the proxy (<c>GET /v1/license</c>) and the credits display. The key is kept in the encrypted store; credits come from the proxy, never from local counting. A signed <c>KARIERA1.*</c> key is verified offline (signature and expiry, public key from <see cref="KarieraOptions.LicensePublicKey"/>) before the proxy is called; <c>KARIERA-DEMO-*</c> keys skip that step.</summary>
internal sealed class RealLicenseService(IKarieraStore store, IGatewayClient gateway, CreditsCache credits, KarieraOptions options, IClock clock) : ILicenseService
{
    private static readonly CreditsInfo Zero = new(0, 0, 0);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(1);
    private DateTimeOffset _lastFailedLookup = DateTimeOffset.MinValue;

    public async Task<LicenseDto> GetAsync(CancellationToken ct = default)
    {
        var record = await store.GetAsync<LicenseRecord>(HostCollections.Settings, HostCollections.LicenseId, ct);
        if (record is null) return new LicenseDto(false, null, null, Zero);
        if (credits.Last is null && DateTimeOffset.UtcNow - _lastFailedLookup > RetryAfterFailure)
        {
            // First look after a restart: ask the proxy. Offline is not an error for a screen that only shows a number, and the screen must not wait for the retries on every call.
            try { await gateway.GetLicenseAsync(ct); }
            catch (Exception e) when (e is GatewayException) { _lastFailedLookup = DateTimeOffset.UtcNow; }
        }
        return new LicenseDto(true, record.LicenseId, record.Expires, credits.Last ?? Zero);
    }

    public async Task<LicenseDto> ActivateAsync(string key, CancellationToken ct = default)
    {
        key = key?.Trim() ?? "";
        if (key.Length == 0) throw ApiException.Invalid(ErrorCodes.InputMissing);
        var offline = VerifyOffline(key);
        var previous = await store.GetAsync<LicenseRecord>(HostCollections.Settings, HostCollections.LicenseId, ct);
        // The gateway client reads the key from the store, so the candidate is stored first and rolled back when the proxy refuses it.
        await store.SaveAsync(HostCollections.Settings, HostCollections.LicenseId, new LicenseRecord(key, null, null), ct);
        try
        {
            var status = await gateway.GetLicenseAsync(ct);
            if (!status.Valid) throw new LicenseException(GatewayErrorCodes.LicenseInvalid, status.Reason ?? "The licence is not valid.");
            var record = new LicenseRecord(key, status.LicenseId, status.Expires ?? offline?.ExpiresAt);
            await store.SaveAsync(HostCollections.Settings, HostCollections.LicenseId, record, ct);
            credits.Report(status.Credits);
            return new LicenseDto(true, record.LicenseId, record.Expires, status.Credits);
        }
        catch (Exception e)
        {
            if (previous is null) await store.DeleteAsync(HostCollections.Settings, HostCollections.LicenseId, CancellationToken.None);
            else await store.SaveAsync(HostCollections.Settings, HostCollections.LicenseId, previous, CancellationToken.None);
            if (e is LicenseException) throw ApiException.Invalid(ErrorCodes.LicenseInvalid);
            if (GatewayErrorMapping.Map(e) is { } mapped) throw mapped;
            throw;
        }
    }

    /// <summary>For a signed key: checks signature and expiry without the network and returns the payload. A forged, malformed or unverifiable key is <c>license_invalid</c>, an expired one <c>license_expired</c>. Other keys return null.</summary>
    private LicensePayload? VerifyOffline(string key)
    {
        if (!LicenseToken.LooksSigned(key)) return null;
        if (!LicenseKeys.TryParsePublicKey(options.LicensePublicKey, out var publicKey)) throw ApiException.Invalid(ErrorCodes.LicenseInvalid);
        var result = LicenseToken.Verify(key, publicKey, clock.UtcNow);
        return result.IsValid ? result.Payload
            : throw ApiException.Invalid(result.Failure == LicenseTokenFailure.Expired ? ErrorCodes.LicenseExpired : ErrorCodes.LicenseInvalid);
    }
}

/// <summary>Criteria, consent and the encrypted export/import of everything in the store (protected by a passphrase the user types).</summary>
internal sealed class RealSettingsService(IKarieraStore store, SqliteKarieraStore sqlite, IClock clock) : ISettingsService
{
    private static readonly string[] CountedCollections = [FactApprovalService.Collection, OfferRepository.Collection, HostCollections.Documents, ApplicationRegistry.Collection, HostCollections.Sources];

    public async Task<SearchCriteria> GetCriteriaAsync(CancellationToken ct = default) =>
        await store.GetAsync<SearchCriteria>(HostCollections.Settings, HostCollections.CriteriaId, ct) ?? new SearchCriteria([], [], null, null, false, [], null);

    public async Task<SearchCriteria> SaveCriteriaAsync(SearchCriteria criteria, CancellationToken ct = default)
    {
        await store.SaveAsync(HostCollections.Settings, HostCollections.CriteriaId, criteria, ct);
        return criteria;
    }

    public async Task<ConsentDto> GetConsentAsync(CancellationToken ct = default)
    {
        var c = await store.GetAsync<ConsentRecord>(HostCollections.Settings, HostCollections.ConsentId, ct);
        return new ConsentDto(c?.AiProcessing == true, c?.GivenAt);
    }

    public async Task<ConsentDto> SetConsentAsync(bool aiProcessing, CancellationToken ct = default)
    {
        var record = new ConsentRecord(aiProcessing, aiProcessing ? clock.UtcNow : null);
        await store.SaveAsync(HostCollections.Settings, HostCollections.ConsentId, record, ct);
        return new ConsentDto(record.AiProcessing, record.GivenAt);
    }

    public async Task<FileDownload> ExportAsync(string passphrase, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(passphrase)) throw ApiException.Invalid(ErrorCodes.InputMissing, "passphrase");
        var bytes = await sqlite.ExportAsync(passphrase, ct);
        return new FileDownload(HostText.Get("export.fileName"), "application/octet-stream", bytes);
    }

    public async Task<ImportResultDto> ImportAsync(byte[] content, string passphrase, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(passphrase)) throw ApiException.Invalid(ErrorCodes.InputMissing, "passphrase");
        try { await sqlite.ImportAsync(content, passphrase, ct); }
        catch (Exception e) when (e is WrongPassphraseException or StorageTamperedException or FormatException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException or InvalidDataException)
        {
            throw ApiException.Invalid(ErrorCodes.ImportInvalid);
        }
        var items = 0;
        foreach (var c in CountedCollections) items += (await store.ListAsync<System.Text.Json.JsonElement>(c, ct)).Count;
        return new ImportResultDto(items);
    }
}

/// <summary>"Delete everything": the store destroys its key, so what is left on disk cannot be read.</summary>
internal sealed class RealWipeService(IKarieraStore store, CreditsCache credits) : IWipeService
{
    public async Task WipeAsync(CancellationToken ct = default)
    {
        await store.WipeAsync(ct);
        credits.Clear();
    }
}
