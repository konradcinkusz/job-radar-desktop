namespace Kariera.Shell.Logic;

/// <summary>What the main window does with a navigation request.</summary>
public enum NavigationDecision
{
    /// <summary>The target is the local host of this run: let it load.</summary>
    Allow,
    /// <summary>A normal web link: never loaded inside the window; may be opened in the default browser after an explicit user click and a confirmation.</summary>
    OpenExternallyAfterConfirmation,
    /// <summary>Anything else (file:, javascript:, data:, blob:, custom schemes, malformed): dropped.</summary>
    Block
}

/// <summary>
/// Navigation allow-list of the main window. Rule: the window only ever shows the local host of this run
/// (http, literal 127.0.0.1, the run's port). It never shows a remote page; web links leave the app only
/// through the default browser, after a user click and a confirmation.
/// </summary>
public sealed class NavigationPolicy
{
    private readonly int _port;

    public NavigationPolicy(int port)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        _port = port;
    }

    public NavigationDecision Decide(string? uri, bool userInitiated)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u)) return NavigationDecision.Block;
        if (u.Scheme == Uri.UriSchemeHttp && IsOwnOrigin(u)) return NavigationDecision.Allow;
        if (u.Scheme is "http" or "https" && !string.IsNullOrEmpty(u.Host))
            return userInitiated ? NavigationDecision.OpenExternallyAfterConfirmation : NavigationDecision.Block;
        return NavigationDecision.Block;
    }

    private bool IsOwnOrigin(Uri u) => u.Host == "127.0.0.1" && u.Port == _port && string.IsNullOrEmpty(u.UserInfo);
}
