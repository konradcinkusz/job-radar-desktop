using System.Diagnostics;
using Kariera.Diagnostics.Logging;
using Kariera.Diagnostics.Pack;
using Kariera.Host.Diagnostics;
using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

public sealed record DiagnosticsItemDto(string Id, string FileName, string Content);
public sealed record DiagnosticsPreviewDto(string FileName, int ZipBytes, bool FileLogging, IReadOnlyList<DiagnosticsItemDto> Items);
public sealed record ExportDiagnosticsRequest(bool CheckProxy = false);

/// <summary>
/// The support pack. The preview lists every file with its full content before anything is saved; the export returns the ZIP to the window, which saves it; the app never sends it anywhere.
/// Both need the host token like every other route (the global guard). <c>DELETE /diagnostics/logs</c> empties the log files and the in-memory buffer.
/// </summary>
internal static class DiagnosticsEndpoints
{
    public static IEndpointRouteBuilder MapDiagnosticsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/diagnostics");
        group.MapGet("/preview", async (DiagnosticsCollector c, DiagnosticsOptions options, CancellationToken ct) =>
        {
            var p = await Build(() => c.PreviewAsync(ct));
            return new DiagnosticsPreviewDto(p.FileName, p.ZipBytes, options.FileLogging, p.Items.Select(i => new DiagnosticsItemDto(i.Id, i.FileName, i.Content)).ToList());
        });
        group.MapPost("/export", async (ExportDiagnosticsRequest? r, DiagnosticsCollector c, StructuredLogger log, CancellationToken ct) =>
        {
            var watch = Stopwatch.StartNew();
            var pack = await Build(() => c.BuildAsync(r?.CheckProxy == true, ct));
            log.Info("diagnostics.export", "diagnostics", watch.ElapsedMilliseconds);
            return Results.File(pack.Zip, "application/zip", pack.FileName);
        });
        group.MapDelete("/logs", (LogSinks logs) =>
        {
            logs.Purge();
            return Results.NoContent();
        });
        return app;
    }

    // A blocked pack is a bug to report, not something the user can fix: a stable code and no detail (the detail would be the thing that was blocked).
    private static async Task<T> Build<T>(Func<Task<T>> build)
    {
        try { return await build(); }
        catch (DiagnosticsLeakException) { throw new ApiException("diagnostics_blocked", 500); }
    }
}
