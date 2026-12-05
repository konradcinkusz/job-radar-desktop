using System.Reflection;
using System.Text.Json;

namespace Kariera.Shell.Logic;

/// <summary>Keys of <c>Resources/shell.pl.json</c>. The Polish wording lives only in that file.</summary>
public static class ShellTextKeys
{
    public const string AppName = "app.name";
    public const string WebView2MissingTitle = "webview2.missing.title";
    public const string WebView2MissingBody = "webview2.missing.body";
    public const string HostFailedTitle = "host.failed.title";
    public const string HostFailedBody = "host.failed.body";
    public const string CrashTitle = "crash.title";
    public const string CrashBody = "crash.body";
    public const string TrayOpen = "tray.open";
    public const string TrayCloseToTray = "tray.closeToTray";
    public const string TrayQuit = "tray.quit";
    public const string TrayHint = "tray.hint";
    public const string ExternalLinkTitle = "externalLink.title";
    public const string ExternalLinkBody = "externalLink.body";
}

/// <summary>Loads the embedded Polish texts. An unknown key returns the key itself, so a UI error path never throws.</summary>
public sealed class ShellText
{
    public const string ResourceName = "Kariera.Shell.Resources.shell.pl.json";

    private readonly IReadOnlyDictionary<string, string> _texts;

    public ShellText(IReadOnlyDictionary<string, string> texts) => _texts = texts;

    public static ShellText LoadFrom(Assembly assembly, string resourceName = ResourceName)
    {
        using var s = assembly.GetManifestResourceStream(resourceName)
                      ?? throw new InvalidOperationException($"Missing embedded resource {resourceName}.");
        return new ShellText(JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? []);
    }

    public bool Has(string key) => _texts.ContainsKey(key);

    public string Get(string key) => _texts.TryGetValue(key, out var v) ? v : key;

    public string Format(string key, params object[] args) => string.Format(Get(key), args);
}
