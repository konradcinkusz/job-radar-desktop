using System.Text.Json;
using Kariera.Core.Abstractions;
using Kariera.Shell.Logic;
using Microsoft.Web.WebView2.Core;

namespace Kariera.Shell.Browser;

/// <summary>
/// Local browser engine for portal searches over the WebView2 DevTools protocol. One page at a time, a navigation timeout, simple
/// captcha heuristics. No evasion of any kind: default user agent, default fingerprint, no stealth scripts, no challenge solving,
/// no retry after a block. Pop-ups and downloads are refused. Only http and https are navigated.
/// </summary>
public sealed class WebView2BrowserDriver : IBrowserDriver, IDisposable
{
    private readonly string _userDataFolder;
    private readonly UiThread _ui;
    private readonly TimeSpan _timeout;
    private readonly SemaphoreSlim _one = new(1, 1);
    private OffscreenWebView? _web;
    private int _lastStatus;

    internal WebView2BrowserDriver(string userDataFolder, UiThread ui, TimeSpan? timeout = null)
    {
        _userDataFolder = userDataFolder;
        _ui = ui;
        _timeout = timeout ?? TimeSpan.FromSeconds(45);
    }

    public async Task<BrowserPage> NavigateAsync(Uri url, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.Scheme is not ("http" or "https")) throw new ArgumentException("Only http and https can be opened.", nameof(url));
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try { return await _ui.RunAsync(() => NavigateOnUiAsync(url, ct)).ConfigureAwait(false); }
        finally { _one.Release(); }
    }

    private async Task<BrowserPage> NavigateOnUiAsync(Uri url, CancellationToken ct)
    {
        if (_web is null)
        {
            _web = await OffscreenWebView.CreateAsync(_userDataFolder, 1280, 900).ConfigureAwait(true);
            var core0 = _web.View.CoreWebView2;
            await core0.CallDevToolsProtocolMethodAsync("Network.enable", "{}").ConfigureAwait(true);
            core0.GetDevToolsProtocolEventReceiver("Network.responseReceived").DevToolsProtocolEventReceived += OnResponseReceived;
        }
        var core = _web.View.CoreWebView2;
        _lastStatus = 0;

        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? s, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult(e.IsSuccess);
        core.NavigationCompleted += Completed;
        try
        {
            core.Navigate(url.AbsoluteUri);
            try { await done.Task.WaitAsync(_timeout, ct).ConfigureAwait(true); }
            catch (TimeoutException)
            {
                core.Stop();
                throw new TimeoutException("The page did not load within the navigation timeout.");
            }
        }
        finally { core.NavigationCompleted -= Completed; }

        var html = await EvaluateStringAsync(core, "document.documentElement ? document.documentElement.outerHTML : ''").ConfigureAwait(true);
        var title = core.DocumentTitle;
        var finalUrl = Uri.TryCreate(core.Source, UriKind.Absolute, out var f) ? f : url;
        var status = _lastStatus;
        var captcha = CaptchaHeuristics.Detect(title, html);
        core.Navigate("about:blank"); // do not keep portal content around
        return new BrowserPage(finalUrl, status, html, captcha);
    }

    private void OnResponseReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
        var root = doc.RootElement;
        // Only the main document response counts; sub-resources (images, scripts) are ignored. Redirects: the last Document wins.
        if (root.TryGetProperty("type", out var type) && type.GetString() == "Document"
            && root.TryGetProperty("response", out var resp) && resp.TryGetProperty("status", out var st))
        {
            _lastStatus = st.GetInt32();
        }
    }

    private static async Task<string> EvaluateStringAsync(CoreWebView2 core, string expression)
    {
        var args = JsonSerializer.Serialize(new { expression, returnByValue = true });
        var json = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args).ConfigureAwait(true);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("result").TryGetProperty("value", out var v) ? v.GetString() ?? "" : "";
    }

    public void Dispose() { _web?.Dispose(); _one.Dispose(); }
}
