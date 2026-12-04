using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class PrepEndpoints
{
    public static void MapPrepEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/prep/{offerId}", (string offerId, IInterviewPrepService s, CancellationToken ct) => s.GetAsync(offerId, ct));
        api.MapPut("/prep/{offerId}/answers/{questionId}", (string offerId, string questionId, SaveAnswerRequest r, IInterviewPrepService s, CancellationToken ct) =>
            s.SaveAnswerAsync(offerId, questionId, r.Answer ?? string.Empty, ct));
    }
}
