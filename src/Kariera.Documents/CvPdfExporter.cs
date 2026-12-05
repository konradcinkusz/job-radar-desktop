using Kariera.Core.Abstractions;

namespace Kariera.Documents;

/// <summary>PDF through the <see cref="IPdfRenderer"/> abstraction (WebView2 in the app, a fake in tests): the same HTML that is shown is the HTML that is printed.</summary>
public static class CvPdfExporter
{
    public static Task<byte[]> ExportAsync(CvDocument doc, CvLayout layout, IPdfRenderer renderer, CancellationToken ct = default) =>
        renderer.RenderAsync(CvHtmlRenderer.Render(doc, layout), ct);
}
