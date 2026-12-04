using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class DirectionsEndpoints
{
    public static void MapDirectionsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/directions", (IDirectionsService s, CancellationToken ct) => s.ListAsync(ct));
        api.MapPost("/directions/refresh", (IDirectionsService s, CancellationToken ct) => s.RefreshAsync(ct)).RequireAi();
        api.MapPost("/directions/{id}/choose", (string id, IDirectionsService s, CancellationToken ct) => s.ChooseAsync(id, ct));
    }
}
