using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Kariera.Shell;

/// <summary>
/// A WebView2 that is never shown: a tool window outside the screen, no taskbar entry, its own user-data folder (so it shares no
/// cookies or cache with the app window). Must be created and used on the UI thread.
/// </summary>
internal sealed class OffscreenWebView : IDisposable
{
    private readonly Form _host;
    public WebView2 View { get; }

    private OffscreenWebView(Form host, WebView2 view) { _host = host; View = view; }

    public static async Task<OffscreenWebView> CreateAsync(string userDataFolder, int width, int height)
    {
        var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            Size = new Size(width, height)
        };
        var view = new WebView2 { Dock = DockStyle.Fill };
        form.Controls.Add(view);
        _ = form.Handle; // create the window handle without showing it
        var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder).ConfigureAwait(true);
        await view.EnsureCoreWebView2Async(env).ConfigureAwait(true);
        var s = view.CoreWebView2.Settings;
        s.AreDevToolsEnabled = false;
        s.AreDefaultContextMenusEnabled = false;
        s.AreDefaultScriptDialogsEnabled = false;
        s.IsStatusBarEnabled = false;
        view.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
        view.CoreWebView2.DownloadStarting += (_, e) => e.Cancel = true;
        return new OffscreenWebView(form, view);
    }

    public void Dispose() { View.Dispose(); _host.Dispose(); }
}
