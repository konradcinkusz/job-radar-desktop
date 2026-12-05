namespace Kariera.Updates;

/// <summary>
/// The only way the updater reaches the network: a plain GET. Implementations send no body, no cookies, no identifiers and follow no redirects;
/// they refuse anything that is not HTTPS and stop reading beyond the given limit (<see cref="UpdateException"/> with <see cref="UpdateErrors.TooLarge"/>).
/// </summary>
public interface IUpdateTransport
{
    Task<byte[]> GetBytesAsync(Uri url, int maxBytes, CancellationToken ct);
    Task DownloadAsync(Uri url, Stream destination, long maxBytes, CancellationToken ct);
}

/// <summary>Starts a downloaded, verified installer. Called only after the user confirmed.</summary>
public interface IInstallerLauncher
{
    Task LaunchAsync(string installerPath, CancellationToken ct);
}

/// <summary><see cref="HttpClient"/> transport. The client must be created without redirects and cookies (the host registration does that).</summary>
public sealed class HttpUpdateTransport(HttpClient http) : IUpdateTransport
{
    public async Task<byte[]> GetBytesAsync(Uri url, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await DownloadAsync(url, ms, maxBytes, ct);
        return ms.ToArray();
    }

    public async Task DownloadAsync(Uri url, Stream destination, long maxBytes, CancellationToken ct)
    {
        if (url.Scheme != Uri.UriSchemeHttps) throw new UpdateException(UpdateErrors.HostNotAllowed);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!res.IsSuccessStatusCode) throw new UpdateException(UpdateErrors.Network);
            if (res.Content.Headers.ContentLength > maxBytes) throw new UpdateException(UpdateErrors.TooLarge);
            await using var s = await res.Content.ReadAsStreamAsync(ct);
            var buf = new byte[81920];
            long total = 0;
            int n;
            while ((n = await s.ReadAsync(buf, ct)) > 0)
            {
                total += n;
                if (total > maxBytes) throw new UpdateException(UpdateErrors.TooLarge);
                await destination.WriteAsync(buf.AsMemory(0, n), ct);
            }
        }
        catch (HttpRequestException) { throw new UpdateException(UpdateErrors.Network); }
        catch (IOException) when (!ct.IsCancellationRequested) { throw new UpdateException(UpdateErrors.Network); }
    }
}

/// <summary>Runs the installer as a normal (interactive) process on Windows. Never called without the user's confirmation.</summary>
public sealed class WindowsInstallerLauncher : IInstallerLauncher
{
    public Task LaunchAsync(string installerPath, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new UpdateException(UpdateErrors.LaunchFailed);
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(installerPath) { UseShellExecute = true });
            if (p is null) throw new UpdateException(UpdateErrors.LaunchFailed);
        }
        catch (System.ComponentModel.Win32Exception) { throw new UpdateException(UpdateErrors.LaunchFailed); }
        return Task.CompletedTask;
    }
}

/// <summary>Other platforms and tests: remembers the path and starts nothing.</summary>
public sealed class FakeInstallerLauncher : IInstallerLauncher
{
    private readonly List<string> _launched = [];
    public IReadOnlyList<string> Launched { get { lock (_launched) return [.. _launched]; } }

    public Task LaunchAsync(string installerPath, CancellationToken ct)
    {
        lock (_launched) _launched.Add(installerPath);
        return Task.CompletedTask;
    }
}
