using Kariera.Core.Domain;
using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class SettingsEndpoints
{
    private const int MaxImportBytes = 20 * 1024 * 1024;
    /// <summary>URL-encoded passphrase of an import.</summary>
    public const string PassphraseHeader = "X-Kariera-Passphrase";

    public static void MapSettingsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/consent", (ISettingsService s, CancellationToken ct) => s.GetConsentAsync(ct));
        api.MapPut("/consent", (SetConsentRequest r, ISettingsService s, CancellationToken ct) => s.SetConsentAsync(r.AiProcessing, ct));

        api.MapGet("/settings/criteria", (ISettingsService s, CancellationToken ct) => s.GetCriteriaAsync(ct));
        api.MapPut("/settings/criteria", (SearchCriteria c, ISettingsService s, CancellationToken ct) =>
            c.Threshold is < 0 or > 100 ? throw ApiException.Invalid("criteria_invalid", "threshold") : s.SaveCriteriaAsync(c, ct));

        // The passphrase is typed by the user; it travels in the body (export) or a header (import, whose body is the file) and never in a URL, so it cannot reach a log.
        api.MapPost("/settings/export", async (ExportRequest r, ISettingsService s, CancellationToken ct) => ApiEndpoints.File(await s.ExportAsync(r.Passphrase ?? "", ct)));
        api.MapPost("/settings/import", async (HttpRequest req, ISettingsService s, CancellationToken ct) =>
        {
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms, ct);
            if (ms.Length > MaxImportBytes) throw new ApiException(ErrorCodes.InputTooLarge, 413);
            var passphrase = Uri.UnescapeDataString(req.Headers[PassphraseHeader].ToString());
            return await s.ImportAsync(ms.ToArray(), passphrase, ct);
        });
    }
}
