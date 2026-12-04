using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class WipeEndpoints
{
    public static void MapWipeEndpoints(this RouteGroupBuilder api)
    {
        // The phrase the user must type comes from the embedded Polish resource; the server compares it, the UI only displays it.
        api.MapGet("/wipe/challenge", () => new WipeChallengeDto(HostText.Get("wipe.phrase")));
        api.MapPost("/wipe", async (WipeRequest r, IWipeService s, CancellationToken ct) =>
        {
            if (!string.Equals(r.Confirmation?.Trim(), HostText.Get("wipe.phrase"), StringComparison.Ordinal)) throw new ApiException(ErrorCodes.WipeNotConfirmed, 400);
            await s.WipeAsync(ct);
            return Results.NoContent();
        });
    }
}
