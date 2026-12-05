using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class SearchEndpoints
{
    public static void MapSearchEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/search/portals", (ISearchService s, CancellationToken ct) => s.ListPortalsAsync(ct));
        api.MapPut("/search/portals/{id}", (string id, SetPortalRequest r, ISearchService s, CancellationToken ct) => s.SetPortalEnabledAsync(id, r.Enabled, ct));
        api.MapGet("/search/kit", (ISearchService s, CancellationToken ct) => s.GetKitAsync(ct));
        api.MapPost("/search/run", (ISearchService s, CancellationToken ct) => s.RunAsync(ct)).RequireAi();
    }
}
