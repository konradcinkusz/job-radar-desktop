using Kariera.Core.Abstractions;
using Microsoft.Web.WebView2.Core;

namespace Kariera.Shell.Pdf;

/// <summary>HTML in, PDF bytes out, on an off-screen WebView2: A4, backgrounds on, no header or footer. The HTML is loaded from a string, never from disk or the network.</summary>
public sealed class WebView2PdfRenderer : IPdfRenderer, IDisposable
{
    // NavigateToString accepts at most 2 MB of UTF-16 text; documents are far smaller.
    private const int MaxHtmlChars = 1_500_000;
    private readonly string _userDataFolder;
    private readonly UiThread _ui;
    private readonly SemaphoreSlim _one = new(1, 1);
    private OffscreenWebView? _web;

    internal WebView2PdfRenderer(string userDataFolder, UiThread ui) { _userDataFolder = userDataFolder; _ui = ui; }

    public async Task<byte[]> RenderAsync(string html, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (html.Length > MaxHtmlChars) throw new ArgumentException("The document is too large to render.", nameof(html));
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try { return await _ui.RunAsync(() => RenderOnUiAsync(html, ct)).ConfigureAwait(false); }
        finally { _one.Release(); }
    }

    private async Task<byte[]> RenderOnUiAsync(string html, CancellationToken ct)
    {
        _web ??= await OffscreenWebView.CreateAsync(_userDataFolder, 1024, 1448).ConfigureAwait(true);
        var core = _web.View.CoreWebView2;
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Done(object? s, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess) loaded.TrySetResult(); else loaded.TrySetException(new InvalidOperationException("The document could not be loaded."));
        }
        core.NavigationCompleted += Done;
        try
        {
            core.NavigateToString(html);
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(true);
        }
        finally { core.NavigationCompleted -= Done; }

        var settings = core.Environment.CreatePrintSettings();
        settings.Orientation = CoreWebView2PrintOrientation.Portrait;
        settings.PageWidth = 8.27;   // A4 in inches
        settings.PageHeight = 11.69;
        settings.MarginTop = settings.MarginBottom = 0.4;
        settings.MarginLeft = settings.MarginRight = 0.4;
        settings.ShouldPrintBackgrounds = true;
        settings.ShouldPrintHeaderAndFooter = false;
        using var stream = await core.PrintToPdfStreamAsync(settings).ConfigureAwait(true);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct).ConfigureAwait(true);
        core.NavigateToString("<html></html>"); // do not keep the document in memory
        return ms.ToArray();
    }

    public void Dispose() { _web?.Dispose(); _one.Dispose(); }
}
