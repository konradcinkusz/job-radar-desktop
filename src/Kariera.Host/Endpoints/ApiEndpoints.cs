using Kariera.Host.Composition;
using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

/// <summary>Maps every area under <c>/api</c>. One small extension method per area, one file per area.</summary>
public static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapKarieraApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/health", () => new { status = "ok" });
        api.MapGet("/onboarding", (OnboardingService s, CancellationToken ct) => s.GetAsync(ct));
        api.MapLicenseEndpoints();
        api.MapSettingsEndpoints();
        api.MapProfileEndpoints();
        api.MapContactEndpoints();
        api.MapFactsEndpoints();
        api.MapDirectionsEndpoints();
        api.MapOffersEndpoints();
        api.MapDocumentsEndpoints();
        api.MapApplicationsEndpoints();
        api.MapPrepEndpoints();
        api.MapSearchEndpoints();
        api.MapWipeEndpoints();
        api.MapUpdatesEndpoints();
        // An unknown API path is a JSON 404, never the single-page fallback.
        api.Map("/{**rest}", () => Results.Json(new ApiError(ErrorCodes.NotFound), statusCode: 404));
        return app;
    }

    /// <summary>Endpoints that call a model need an activated licence and the user's consent to AI processing. The real modules check it too (the gateway client refuses without consent); this is the host's own guard.</summary>
    internal static RouteHandlerBuilder RequireAi(this RouteHandlerBuilder route) => route.AddEndpointFilter(async (ctx, next) =>
    {
        var sp = ctx.HttpContext.RequestServices;
        var ct = ctx.HttpContext.RequestAborted;
        if (!(await sp.GetRequiredService<ILicenseService>().GetAsync(ct)).Activated) throw new ApiException(ErrorCodes.LicenseRequired, 403);
        if (!(await sp.GetRequiredService<ISettingsService>().GetConsentAsync(ct)).AiProcessing) throw new ApiException(ErrorCodes.ConsentRequired, 403);
        return await next(ctx);
    });

    internal static IResult File(FileDownload f) => Results.File(f.Content, f.ContentType, f.FileName);
}
