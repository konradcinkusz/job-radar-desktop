using Kariera.Core.Domain;
using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class SettingsEndpoints
{
    private const int MaxImportBytes = 20 * 1024 * 1024;

    public static void MapSettingsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/consent", (ISettingsService s, CancellationToken ct) => s.GetConsentAsync(ct));
        api.MapPut("/consent", (SetConsentRequest r, ISettingsService s, CancellationToken ct) => s.SetConsentAsync(r.AiProcessing, ct));

        api.MapGet("/settings/criteria", (ISettingsService s, CancellationToken ct) => s.GetCriteriaAsync(ct));
        api.MapPut("/settings/criteria", (SearchCriteria c, ISettingsService s, CancellationToken ct) =>
            c.Threshold is < 0 or > 100 ? throw ApiException.Invalid("criteria_invalid", "threshold") : s.SaveCriteriaAsync(c, ct));

        api.MapGet("/settings/export", async (ISettingsService s, CancellationToken ct) => ApiEndpoints.File(await s.ExportAsync(ct)));
        api.MapPost("/settings/import", async (HttpRequest req, ISettingsService s, CancellationToken ct) =>
        {
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms, ct);
            if (ms.Length > MaxImportBytes) throw new ApiException(ErrorCodes.InputTooLarge, 413);
            return await s.ImportAsync(ms.ToArray(), ct);
        });
    }
}
