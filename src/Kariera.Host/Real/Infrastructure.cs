using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Gateway.Client;
using Kariera.Host.Composition;
using Kariera.Host.Services;
using Kariera.Offers.Search;
using Kariera.Profile.Facts;
using Kariera.Profile.Interview;
using Kariera.Signing;

namespace Kariera.Host.Real;

/// <summary>Names of the host-owned collections in the encrypted store (the modules own theirs).</summary>
internal static class HostCollections
{
    public const string Settings = "host.settings";
    public const string Documents = "host.documents";
    public const string Assessments = "host.assessments";
    public const string Prep = "host.prep";
    public const string Sources = "host.sources";

    public const string ConsentId = "consent", LicenseId = "license", CriteriaId = "criteria", InterviewId = "interview", ContactId = "contact";
}

internal sealed record ConsentRecord(bool AiProcessing, DateTimeOffset? GivenAt);
internal sealed record LicenseRecord(string Key, string? LicenseId, DateTimeOffset? Expires);
internal sealed record InterviewRecord(bool Started, InterviewSession Session);
internal sealed record ContactRecord(string FullName, string? Email, string? Phone, string? City);

/// <summary>The licence key lives in the encrypted store; the gateway client asks for it on every request.</summary>
internal sealed class StoreLicenseTokenProvider(IKarieraStore store) : ILicenseTokenProvider
{
    public async Task<string?> GetTokenAsync(CancellationToken ct = default) =>
        (await store.GetAsync<LicenseRecord>(HostCollections.Settings, HostCollections.LicenseId, ct))?.Key;
}

/// <summary>The consent switch of the settings screen is the only source of consent: without it the gateway client makes no network call.</summary>
internal sealed class StoreConsentProvider(IKarieraStore store) : IConsentProvider
{
    public async Task<bool> HasConsentAsync(CancellationToken ct = default) =>
        (await store.GetAsync<ConsentRecord>(HostCollections.Settings, HostCollections.ConsentId, ct))?.AiProcessing == true;
}

/// <summary>Keeps the balance the proxy reported with the latest step, so the credits bar needs no extra request.</summary>
internal sealed class CreditsCache : ICreditsSink
{
    private volatile CreditsInfo? _last;
    public CreditsInfo? Last => _last;
    public void Report(CreditsInfo credits) => _last = credits;
    public void Clear() => _last = null;
}

/// <summary>Feeds the pseudonymiser with the person the user told us about, so a name the patterns cannot recognise is masked as well.</summary>
internal sealed class StoreKnownEntities(IKarieraStore store) : IKnownEntitiesProvider
{
    public async Task<PseudonymContext> GetAsync(CancellationToken ct = default)
    {
        var c = await store.GetAsync<ContactRecord>(HostCollections.Settings, HostCollections.ContactId, ct);
        if (c is null || string.IsNullOrWhiteSpace(c.FullName)) return PseudonymContext.Empty;
        var parts = c.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length < 2 ? PseudonymContext.Empty : new PseudonymContext([new Kariera.Pseudonymization.PersonEntity(parts[0], parts[^1])], []);
    }
}

/// <summary>PDF through the shell's renderer when there is one, else the fake renderer (headless Linux, tests): the PDF then carries a marker instead of pages.</summary>
internal sealed class LazyPdfRenderer(PlatformServices platform) : IPdfRenderer
{
    private readonly IPdfRenderer _fallback = new Kariera.Documents.Testing.FakePdfRenderer();
    public Task<byte[]> RenderAsync(string html, CancellationToken ct = default) => (platform.Pdf ?? _fallback).RenderAsync(html, ct);
}

/// <summary>Browser driver of the shell when there is one; otherwise every navigation fails, which a search run reports as "navigation failed" for that portal.</summary>
internal sealed class LazyBrowserDriver(PlatformServices platform) : IBrowserDriver
{
    public Task<BrowserPage> NavigateAsync(Uri url, CancellationToken ct = default) =>
        (platform.Browser ?? throw new InvalidOperationException("No browser engine is available in this run.")).NavigateAsync(url, ct);
}

/// <summary>Verifies the signed portal configuration with the vendor's minisign public key from configuration.</summary>
internal sealed class MinisignPortalConfigVerifier(string publicKey) : IPortalConfigVerifier
{
    public bool Verify(ReadOnlyMemory<byte> content, string signature, out string? reason)
    {
        if (!MinisignPublicKey.TryParse(publicKey, out var key, out var keyError)) { reason = keyError ?? "public key is not valid"; return false; }
        if (!MinisignSignature.TryParse(signature, out var sig, out var sigError)) { reason = sigError ?? "signature is not valid"; return false; }
        var check = MinisignVerifier.Verify(content.ToArray(), key!, sig!);
        reason = check.IsValid ? null : check.Reason;
        return check.IsValid;
    }
}

/// <summary>Used when no public key is configured: no remote portal configuration is ever accepted, the embedded list stays.</summary>
internal sealed class RejectingPortalConfigVerifier : IPortalConfigVerifier
{
    public bool Verify(ReadOnlyMemory<byte> content, string signature, out string? reason) { reason = "no public key is configured"; return false; }
}

/// <summary>Shared reads used by several services.</summary>
internal sealed class HostData(IKarieraStore store, FactApprovalService facts)
{
    public Task<IReadOnlyList<Fact>> ApprovedFactsAsync(CancellationToken ct) => facts.ApprovedFactsAsync(ct);

    public async Task<SearchCriteria> CriteriaAsync(CancellationToken ct) =>
        await store.GetAsync<SearchCriteria>(HostCollections.Settings, HostCollections.CriteriaId, ct)
        ?? new SearchCriteria([], [], null, null, false, [], null);

    public async Task<Kariera.Documents.CvContact> ContactAsync(CancellationToken ct)
    {
        var c = await store.GetAsync<ContactRecord>(HostCollections.Settings, HostCollections.ContactId, ct);
        return c is null || string.IsNullOrWhiteSpace(c.FullName)
            ? new Kariera.Documents.CvContact(HostText.Get("doc.contact.placeholder"))
            : new Kariera.Documents.CvContact(c.FullName, c.Email, c.Phone, c.City);
    }
}

/// <summary>Turns the gateway client's typed failures into the stable codes of the host's error body (the UI maps <c>error.&lt;code&gt;</c>).</summary>
internal static class GatewayErrorMapping
{
    public static ApiException? Map(Exception e) => e switch
    {
        ApiException api => api,
        CreditsExhaustedException => new ApiException(ErrorCodes.CreditsExhausted, 402),
        ConsentRequiredException => new ApiException(ErrorCodes.ConsentRequired, 403),
        GatewayOfflineException => new ApiException("gateway_offline", 503),
        InputTooLargeException => new ApiException(ErrorCodes.InputTooLarge, 413),
        RateLimitedException => new ApiException("rate_limited", 429),
        GatewayException g when g.Code is GatewayErrorCodes.LicenseInvalid or GatewayErrorCodes.LicenseExpired => new ApiException(g.Code, 403),
        GatewayException g => new ApiException(g.Code switch
        {
            GatewayErrorCodes.UpstreamError or GatewayErrorCodes.BadResponse => "upstream_error",
            GatewayErrorCodes.PseudonymizationFailed => "pseudonymization_failed",
            _ => "ai_unavailable",
        }, g.Code == GatewayErrorCodes.UpstreamError ? 502 : 503),
        _ => null,
    };
}
