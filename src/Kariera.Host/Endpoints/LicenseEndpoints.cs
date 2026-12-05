using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class LicenseEndpoints
{
    public static void MapLicenseEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/license", (ILicenseService s, CancellationToken ct) => s.GetAsync(ct));
        api.MapPost("/license/activate", (ActivateLicenseRequest r, ILicenseService s, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(r.Key) ? throw ApiException.Invalid(ErrorCodes.InputMissing) : s.ActivateAsync(r.Key.Trim(), ct));
    }
}
