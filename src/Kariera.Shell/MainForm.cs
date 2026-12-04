using System.Diagnostics;
using Kariera.Shell.Logic;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Kariera.Shell;

/// <summary>
/// The one window: a single WebView2 on the loopback URL. Navigation is limited by <see cref="NavigationPolicy"/>; the access token
/// is attached to requests for the local origin as a header (never in the URL, never logged).
/// </summary>
internal sealed class MainForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly Uri _baseUri;
    private readonly string _token;
    private readonly NavigationPolicy _policy;
    private readonly ShellText _text;
    private readonly Func<bool> _closeToTray;
    private readonly Action _quit;
    private readonly string _userDataFolder;
    private bool _reallyClosing;

    public MainForm(Uri baseUri, string token, string userDataFolder, ShellText text, Icon icon, Func<bool> closeToTray, Action quit)
    {
        _baseUri = baseUri;
        _token = token;
        _userDataFolder = userDataFolder;
        _policy = new NavigationPolicy(baseUri.Port);
        _text = text;
        _closeToTray = closeToTray;
        _quit = quit;
        Text = text.Get(ShellTextKeys.AppName);
        Icon = icon;
        MinimumSize = new Size(900, 600);
        Size = new Size(1280, 860);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_web);
    }

    public async Task InitializeWebViewAsync()
    {
        var env = await CoreWebView2Environment.CreateAsync(null, _userDataFolder).ConfigureAwait(true);
        await _web.EnsureCoreWebView2Async(env).ConfigureAwait(true);
        var core = _web.CoreWebView2;
#if DEBUG
        const bool debug = true;
#else
        const bool debug = false;
#endif
        core.Settings.AreDevToolsEnabled = debug;
        core.Settings.AreDefaultContextMenusEnabled = debug;
        core.Settings.AreBrowserAcceleratorKeysEnabled = debug;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;

        // Token as a header on requests to our own origin only.
        core.AddWebResourceRequestedFilter(_baseUri.GetLeftPart(UriPartial.Authority) + "/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => e.Request.Headers.SetHeader(AccessToken.HeaderName, _token);

        core.NavigationStarting += OnNavigationStarting;
        core.NewWindowRequested += OnNewWindowRequested;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.ProcessFailed += OnProcessFailed;

        core.Navigate(_baseUri.AbsoluteUri);
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        var decision = _policy.Decide(e.Uri, e.IsUserInitiated);
        if (decision == NavigationDecision.Allow) return;
        e.Cancel = true;
        if (decision == NavigationDecision.OpenExternallyAfterConfirmation) ConfirmAndOpenExternally(e.Uri);
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true; // never a second window
        if (_policy.Decide(e.Uri, e.IsUserInitiated) == NavigationDecision.OpenExternallyAfterConfirmation) ConfirmAndOpenExternally(e.Uri);
    }

    private void ConfirmAndOpenExternally(string uri)
    {
        var answer = MessageBox.Show(this, _text.Format(ShellTextKeys.ExternalLinkBody, uri), _text.Get(ShellTextKeys.ExternalLinkTitle),
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer == DialogResult.Yes && Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        // The renderer crashed or hung: reload the local page (state lives in the host, not in the page).
        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            BeginInvoke(() => _web.CoreWebView2.Reload());
    }

    public void ShowAndActivate()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    public void CloseForReal() { _reallyClosing = true; Close(); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_reallyClosing && e.CloseReason == CloseReason.UserClosing)
        {
            if (_closeToTray()) { e.Cancel = true; Hide(); return; }
            e.Cancel = true;
            _quit();
            return;
        }
        base.OnFormClosing(e);
    }
}
