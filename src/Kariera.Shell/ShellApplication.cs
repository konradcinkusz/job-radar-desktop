using System.Diagnostics;
using Kariera.Core.Abstractions;
using Kariera.Shell.Browser;
using Kariera.Shell.Hosting;
using Kariera.Shell.Logic;
using Kariera.Shell.Pdf;
using Microsoft.Web.WebView2.Core;

namespace Kariera.Shell;

/// <summary>Application context: starts the host, shows the window, owns the tray icon and shuts everything down in order.</summary>
internal sealed class ShellApplication : ApplicationContext
{
    /// <summary>Evergreen WebView2 bootstrapper download page (official Microsoft redirect).</summary>
    private const string WebView2BootstrapperUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    private readonly ShellText _text;
    private readonly ShellPaths _paths;
    private readonly IKarieraHostLauncher _launcher;
    private readonly Kariera.Host.Composition.PlatformServices _platform;
    private readonly NotifyIcon _tray = new();
    private readonly Icon _icon = TrayIconFactory.Create();
    private ShellSettings _settings;
    private MainForm? _form;
    private IRunningHost? _host;
    private WebView2PdfRenderer? _pdf;
    private WebView2BrowserDriver? _browser;
    private bool _quitting;

    /// <summary>The same engines, also handed to the host through <see cref="Kariera.Host.Composition.PlatformServices"/>.</summary>
    public static IPdfRenderer? PdfRenderer { get; private set; }
    public static IBrowserDriver? BrowserDriver { get; private set; }

    public ShellApplication(ShellText text, ShellPaths paths, IKarieraHostLauncher launcher, Kariera.Host.Composition.PlatformServices platform)
    {
        _platform = platform;
        _text = text;
        _paths = paths;
        _launcher = launcher;
        _settings = LoadSettings();
    }

    public static string? FindMissingWebView2()
    {
        try { return CoreWebView2Environment.GetAvailableBrowserVersionString() is { Length: > 0 } ? null : "missing"; }
        catch (WebView2RuntimeNotFoundException) { return "missing"; }
    }

    public async Task StartAsync()
    {
        try
        {
            var port = LoopbackPort.FindFree();
            var token = AccessToken.Generate();
            _host = await _launcher.StartAsync(new HostStartOptions(port, token)).ConfigureAwait(true);

            var ui = UiThread.Capture();
            _pdf = new WebView2PdfRenderer(_paths.PdfUserData, ui);
            _browser = new WebView2BrowserDriver(_paths.SearchUserData, ui);
            PdfRenderer = _pdf;
            BrowserDriver = _browser;
            _platform.Pdf = _pdf; // the host reads these on every call: PDF export and local portal search now use WebView2
            _platform.Browser = _browser;

            Directory.CreateDirectory(_paths.WebView2UserData);
            _form = new MainForm(_host.BaseUri, token, _paths.WebView2UserData, _text, _icon, () => _settings.CloseToTray, () => _ = QuitAsync());
            SetUpTray();
            _form.Show();
            await _form.InitializeWebViewAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CrashHandler.Log(_paths, ex);
            MessageBox.Show(_text.Get(ShellTextKeys.HostFailedBody), _text.Get(ShellTextKeys.HostFailedTitle), MessageBoxButtons.OK, MessageBoxIcon.Error);
            await QuitAsync().ConfigureAwait(true);
        }
    }

    public static void OfferWebView2Download(ShellText text)
    {
        var answer = MessageBox.Show(text.Get(ShellTextKeys.WebView2MissingBody), text.Get(ShellTextKeys.WebView2MissingTitle),
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer == DialogResult.Yes) Process.Start(new ProcessStartInfo(WebView2BootstrapperUrl) { UseShellExecute = true });
    }

    public void Activate() => _form?.ShowAndActivate();

    /// <summary>Called from another thread when a second instance asks to be shown.</summary>
    public void BeginInvokeActivate() { var f = _form; if (f is { IsHandleCreated: true }) f.BeginInvoke(f.ShowAndActivate); }

    private void SetUpTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(_text.Get(ShellTextKeys.TrayOpen), null, (_, _) => Activate());
        var closeToTray = new ToolStripMenuItem(_text.Get(ShellTextKeys.TrayCloseToTray)) { CheckOnClick = true, Checked = _settings.CloseToTray };
        closeToTray.CheckedChanged += (_, _) => { _settings = _settings with { CloseToTray = closeToTray.Checked }; SaveSettings(); };
        menu.Items.Add(closeToTray);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_text.Get(ShellTextKeys.TrayQuit), null, (_, _) => _ = QuitAsync());
        _tray.Icon = _icon;
        _tray.Text = _text.Get(ShellTextKeys.AppName);
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => Activate();
        _tray.Visible = true;
    }

    /// <summary>Graceful shutdown: window, WebView2 helpers, host, tray, then the message loop.</summary>
    public async Task QuitAsync()
    {
        if (_quitting) return;
        _quitting = true;
        _tray.Visible = false;
        _form?.CloseForReal();
        PdfRenderer = null;
        BrowserDriver = null;
        _platform.Pdf = null;
        _platform.Browser = null;
        _pdf?.Dispose();
        _browser?.Dispose();
        if (_host is not null)
        {
            try { await _host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true); }
            catch (TimeoutException) { /* the process ends right after; Kestrel dies with it */ }
        }
        _tray.Dispose();
        _icon.Dispose();
        ExitThread();
    }

    private ShellSettings LoadSettings()
    {
        try { return ShellSettings.Parse(File.Exists(_paths.SettingsFile) ? File.ReadAllText(_paths.SettingsFile) : null); }
        catch (IOException) { return new ShellSettings(); }
    }

    private void SaveSettings()
    {
        try { Directory.CreateDirectory(_paths.Root); File.WriteAllText(_paths.SettingsFile, _settings.ToJson()); }
        catch (IOException) { /* a setting that cannot be saved is not worth a crash */ }
    }
}
