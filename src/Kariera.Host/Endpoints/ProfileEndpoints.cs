using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class ProfileEndpoints
{
    private const int MaxCvChars = 200_000;
    private const int MaxCvFileBase64 = 12 * 1024 * 1024;

    public static void MapProfileEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/interview", (IProfileService s, CancellationToken ct) => s.GetInterviewAsync(ct));
        api.MapPost("/interview/start", (StartInterviewRequest r, IProfileService s, CancellationToken ct) => s.StartInterviewAsync(r.FromScratch, ct)).RequireAi();
        api.MapPost("/interview/answer", (InterviewAnswerRequest r, IProfileService s, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(r.QuestionId) ? throw ApiException.Invalid(ErrorCodes.InputMissing) : s.AnswerAsync(r, ct)).RequireAi();

        api.MapGet("/cv/sources", (IProfileService s, CancellationToken ct) => s.ListSourcesAsync(ct));
        api.MapPost("/cv/import", (CvImportRequest r, IProfileService s, CancellationToken ct) =>
        {
            var hasText = !string.IsNullOrWhiteSpace(r.Text);
            var hasFile = !string.IsNullOrEmpty(r.ContentBase64);
            if (string.IsNullOrWhiteSpace(r.Name) || hasText == hasFile) throw ApiException.Invalid(ErrorCodes.InputMissing);
            if ((r.Text?.Length ?? 0) > MaxCvChars || (r.ContentBase64?.Length ?? 0) > MaxCvFileBase64) throw new ApiException(ErrorCodes.InputTooLarge, 413);
            return s.ImportCvAsync(r, ct);
        }).RequireAi();
    }
}
