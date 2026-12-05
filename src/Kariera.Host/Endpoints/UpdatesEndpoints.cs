using Kariera.Host.Services;
using Kariera.Updates;

namespace Kariera.Host.Endpoints;

/// <summary>State of the in-app updater. <c>State</c> is a code (<c>disabled</c>, <c>notChecked</c>, <c>upToDate</c>, <c>available</c>, <c>intermediateRequired</c>, <c>rejected</c>, <c>failed</c>); <c>Error</c> is an <c>update_*</c> code.</summary>
public sealed record UpdateStatusDto(bool Enabled, string InstalledVersion, string State, string? LatestVersion, string? Notes, long? Size, DateTimeOffset? PublishedAt, string? Error);

/// <summary>Body of <c>POST /api/updates/install</c>: <c>Confirm</c> must be true, the user's explicit click.</summary>
public sealed record InstallUpdateRequest(bool Confirm);

internal static class UpdatesEndpoints
{
    public static void MapUpdatesEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/updates/status", (UpdateService s) => ToDto(s, s.Status));
        api.MapPost("/updates/check", async (UpdateService s, CancellationToken ct) => ToDto(s, await s.CheckAsync(ct)));
        api.MapPost("/updates/install", async (InstallUpdateRequest? r, UpdateService s, CancellationToken ct) =>
        {
            try { await s.InstallAsync(r?.Confirm == true, ct); }
            catch (UpdateException e) { throw Map(e.Code); }
            return Results.NoContent();
        });
    }

    private static UpdateStatusDto ToDto(UpdateService s, UpdateCheckResult r)
    {
        var m = r.Manifest;
        // Release notes and the latest version are shown only for a release the user could act on.
        var shown = r.State is UpdateState.Available or UpdateState.IntermediateRequired ? m : null;
        return new(s.Enabled, r.Installed.ToString(), char.ToLowerInvariant(r.State.ToString()[0]) + r.State.ToString()[1..],
            m?.Version.ToString(), shown?.Notes, shown?.Size, shown?.PublishedAt, r.ErrorCode);
    }

    private static ApiException Map(string code) => code switch
    {
        UpdateErrors.ConfirmationRequired => new ApiException("update_confirmation_required", 400),
        UpdateErrors.Disabled => new ApiException("update_disabled", 409),
        UpdateErrors.NotAvailable => new ApiException("update_not_available", 409),
        UpdateErrors.Network => new ApiException("update_network", 502),
        UpdateErrors.SignatureInvalid => new ApiException("update_signature_invalid", 502),
        UpdateErrors.ManifestInvalid => new ApiException("update_manifest_invalid", 502),
        UpdateErrors.HostNotAllowed => new ApiException("update_host_not_allowed", 502),
        UpdateErrors.TooLarge => new ApiException("update_too_large", 502),
        UpdateErrors.HashMismatch => new ApiException("update_hash_mismatch", 502),
        _ => new ApiException("update_launch_failed", 500),
    };
}
