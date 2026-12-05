using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class OffersEndpoints
{
    private const int MaxOfferChars = 60_000;

    public static void MapOffersEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/offers", (string? view, IOffersService s, CancellationToken ct) =>
        {
            var parsed = OfferView.All;
            if (!string.IsNullOrEmpty(view) && !Enum.TryParse(view, true, out parsed)) throw ApiException.Invalid("view_invalid");
            return s.ListAsync(parsed, ct);
        });
        api.MapGet("/offers/{id}", (string id, IOffersService s, CancellationToken ct) => s.GetAsync(id, ct));
        api.MapPost("/offers/import", (ImportOfferRequest r, IOffersService s, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Text)) throw ApiException.Invalid(ErrorCodes.InputMissing);
            if (r.Text.Length > MaxOfferChars) throw new ApiException(ErrorCodes.InputTooLarge, 413);
            return s.ImportAsync(r, ct);
        }).RequireAi();
        api.MapPost("/offers/{id}/dismiss", (string id, IOffersService s, CancellationToken ct) => s.DismissAsync(id, ct));
    }
}
