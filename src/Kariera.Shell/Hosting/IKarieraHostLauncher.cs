namespace Kariera.Shell.Hosting;

/// <summary>What the shell needs to start the local host. The access token is handed over in memory only.</summary>
public sealed record HostStartOptions(int Port, string AccessToken)
{
    public Uri BaseUri => new($"http://127.0.0.1:{Port}/");
}

/// <summary>A started host. Disposing it stops the host gracefully.</summary>
public interface IRunningHost : IAsyncDisposable
{
    Uri BaseUri { get; }
}

/// <summary>
/// Seam between the shell and <c>Kariera.Host</c>. The shell owns port and token; the host must listen only on 127.0.0.1:Port and
/// require the token (header <see cref="Logic.AccessToken.HeaderName"/>) on every request.
/// </summary>
public interface IKarieraHostLauncher
{
    Task<IRunningHost> StartAsync(HostStartOptions options, CancellationToken ct = default);
}
