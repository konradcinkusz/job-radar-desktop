using System.Diagnostics;
using Kariera.Diagnostics.Logging;
using Kariera.Host.Services;

namespace Kariera.Host.Diagnostics;

/// <summary>
/// Logs what support needs from a request and nothing else: the area (a fixed list, never the path), the stable error code and the duration. Only warnings, errors and slow calls are logged;
/// a successful quick request leaves no trace. Nothing from the request or the response body is read, and an exception is logged by its type only. The wipe area is never logged, so "delete everything" leaves no log behind.
/// </summary>
internal sealed class RequestLogMiddleware(RequestDelegate next, StructuredLogger log)
{
    public const long SlowMs = 3000;
    private static readonly HashSet<string> Areas = new(StringComparer.Ordinal)
    {
        "health", "onboarding", "license", "consent", "settings", "cv", "interview", "facts", "directions", "offers", "documents", "applications", "prep", "search", "diagnostics",
    };

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path;
        if (!path.StartsWithSegments("/api")) { await next(ctx); return; }
        var segment = path.Value!.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault()?.ToLowerInvariant();
        if (segment == "wipe") { await next(ctx); return; }
        var area = segment is not null && Areas.Contains(segment) ? segment : "other";
        var watch = Stopwatch.StartNew();
        try
        {
            await next(ctx);
        }
        catch (ApiException e)
        {
            log.Write("api.refused", e.Status >= 500 ? LogSeverity.Error : LogSeverity.Warning, area, LogEventSchema.IsToken(e.Code) ? e.Code : "api_error", watch.ElapsedMilliseconds);
            throw;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.Failure("api.failed", area, e, watch.ElapsedMilliseconds);
            throw;
        }
        var status = ctx.Response.StatusCode;
        if (status >= 500) log.Write("api.response", LogSeverity.Error, area, "http_5xx", watch.ElapsedMilliseconds);
        else if (status >= 400) log.Write("api.response", LogSeverity.Warning, area, $"http_{status}", watch.ElapsedMilliseconds);
        else if (watch.ElapsedMilliseconds >= SlowMs) log.Write("api.slow", LogSeverity.Warning, area, null, watch.ElapsedMilliseconds);
    }
}
