namespace Kariera.Shell.Logic;

/// <summary>Folders under %LOCALAPPDATA%\Kariera. The root is passed in so tests do not touch the real profile.</summary>
public sealed class ShellPaths(string localAppData)
{
    private readonly string _root = Path.Combine(localAppData, "Kariera");

    public string Root => _root;
    /// <summary>User-data folder of the window that shows the app UI.</summary>
    public string WebView2UserData => Path.Combine(_root, "WebView2");
    /// <summary>Separate profile for the PDF renderer (no cookies or cache shared with anything else).</summary>
    public string PdfUserData => Path.Combine(_root, "WebView2-pdf");
    /// <summary>Separate profile for portal searches.</summary>
    public string SearchUserData => Path.Combine(_root, "WebView2-search");
    public string Logs => Path.Combine(_root, "logs");
    public string SettingsFile => Path.Combine(_root, "shell-settings.json");
}
