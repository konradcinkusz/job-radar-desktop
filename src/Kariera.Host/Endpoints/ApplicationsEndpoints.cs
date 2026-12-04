using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class ApplicationsEndpoints
{
    public static void MapApplicationsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/applications", (IApplicationsService s, CancellationToken ct) => s.ListAsync(ct));
        api.MapGet("/applications/reminders", (IApplicationsService s, CancellationToken ct) => s.ListDueRemindersAsync(ct));
        api.MapPost("/applications", (AddApplicationRequest r, IApplicationsService s, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(r.OfferId) ? throw ApiException.Invalid(ErrorCodes.InputMissing) : s.AddAsync(r, ct));
        api.MapPut("/applications/{id}", (string id, UpdateApplicationRequest r, IApplicationsService s, CancellationToken ct) => s.UpdateAsync(id, r, ct));
        api.MapDelete("/applications/{id}", async (string id, IApplicationsService s, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); });
    }
}
