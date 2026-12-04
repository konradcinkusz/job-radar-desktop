using System.Reflection;

namespace Kariera.Shell.Hosting;

/// <summary>
/// Simplest launcher that works with a host that only has a top-level <c>Program.cs</c>: it runs the host assembly's entry point on a
/// background thread with <c>--urls</c> and <c>--Kariera:AccessToken</c> (in-process arguments, not visible to other processes) and waits
/// until the port accepts connections. Limitation: the entry point offers no stop handle, so <see cref="IRunningHost.DisposeAsync"/>
/// cannot stop Kestrel early; the thread is a background thread and ends with the process. Replace with a launcher over a host-owned
/// <c>KarieraHost.StartAsync(options)</c> as soon as the host exposes one.
/// </summary>
public sealed class EntryPointHostLauncher(Assembly hostAssembly) : IKarieraHostLauncher
{
    public async Task<IRunningHost> StartAsync(HostStartOptions options, CancellationToken ct = default)
    {
        var entry = hostAssembly.EntryPoint ?? throw new InvalidOperationException("The host assembly has no entry point.");
        string[] args = [$"--urls={options.BaseUri.GetLeftPart(UriPartial.Authority)}", $"--Kariera:AccessToken={options.AccessToken}"];
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var result = entry.GetParameters().Length == 0 ? entry.Invoke(null, null) : entry.Invoke(null, [args]);
                if (result is Task t) t.GetAwaiter().GetResult();
            }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true, Name = "Kariera.Host" };
        thread.Start();

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (failure is not null) throw new InvalidOperationException("The local host failed to start.", failure);
            if (await CanConnectAsync(options.Port, ct).ConfigureAwait(false)) return new Running(options.BaseUri);
            await Task.Delay(100, ct).ConfigureAwait(false);
        }
        throw new TimeoutException("The local host did not start in time.");
    }

    private static async Task<bool> CanConnectAsync(int port, CancellationToken ct)
    {
        using var c = new System.Net.Sockets.TcpClient();
        try { await c.ConnectAsync(System.Net.IPAddress.Loopback, port, ct).ConfigureAwait(false); return true; }
        catch (System.Net.Sockets.SocketException) { return false; }
    }

    private sealed class Running(Uri baseUri) : IRunningHost
    {
        public Uri BaseUri { get; } = baseUri;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
