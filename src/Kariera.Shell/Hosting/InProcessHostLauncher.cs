using Kariera.Host.Composition;

namespace Kariera.Shell.Hosting;

/// <summary>
/// Starts <c>Kariera.Host</c> in this process through its start hook (<see cref="KarieraHost.StartAsync"/>): loopback only, the per-run token required on every request,
/// real modules, data in <paramref name="dataDir"/>. The <see cref="PlatformServices"/> instance is shared with the host, which reads the WebView2 PDF renderer and
/// browser driver from it on every call, so the shell can fill them in once its UI thread is ready.
/// </summary>
public sealed class InProcessHostLauncher(PlatformServices platform, string dataDir) : IKarieraHostLauncher
{
    public async Task<IRunningHost> StartAsync(HostStartOptions options, CancellationToken ct = default)
    {
        var host = await KarieraHost.StartAsync(new KarieraHostOptions(options.Port, options.AccessToken, dataDir, platform), null, ct).ConfigureAwait(false);
        return new Running(host);
    }

    private sealed class Running(RunningKarieraHost host) : IRunningHost
    {
        public Uri BaseUri => host.BaseUri;
        public ValueTask DisposeAsync() => host.DisposeAsync();
    }
}
