using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class FactsEndpoints
{
    public static void MapFactsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/facts", (string? status, IFactsService s, CancellationToken ct) =>
        {
            FactStatus? parsed = null;
            if (!string.IsNullOrEmpty(status))
            {
                if (!Enum.TryParse<FactStatus>(status, true, out var p)) throw ApiException.Invalid("status_invalid");
                parsed = p;
            }
            return s.ListAsync(parsed, ct);
        });
        api.MapPost("/facts/{id}/approve", (string id, IFactsService s, CancellationToken ct) => s.ApproveAsync(id, ct));
        api.MapPut("/facts/{id}", (string id, EditFactRequest r, IFactsService s, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(r.Text) ? throw ApiException.Invalid(ErrorCodes.InputMissing) : s.EditAsync(id, r.Text.Trim(), ct));
        api.MapPost("/facts/{id}/reject", (string id, IFactsService s, CancellationToken ct) => s.RejectAsync(id, ct));
    }
}
