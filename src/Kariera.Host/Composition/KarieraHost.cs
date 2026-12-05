using Kariera.Host.Security;

namespace Kariera.Host.Composition;

/// <summary>What the shell passes to start the host: the loopback port, the per-run token, the data folder and what only the shell can provide.</summary>
public sealed record KarieraHostOptions(int Port, string AccessToken, string? DataDir = null, PlatformServices? Platform = null);

/// <summary>A started host: <see cref="BaseUri"/> is the address that is bound; open <see cref="LoginUri"/> once in the window and the host answers with its cookie.</summary>
public sealed class RunningKarieraHost(WebApplication app, Uri baseUri, string token) : IAsyncDisposable
{
    public Uri BaseUri { get; } = baseUri;
    public string AccessToken { get; } = token;
    /// <summary>The one-time address that carries the token (accepted only on <c>GET /</c>).</summary>
    public Uri LoginUri => new(BaseUri, $"?{HostAccess.QueryName}={Uri.EscapeDataString(AccessToken)}");

    public async ValueTask DisposeAsync()
    {
        await app.StopAsync();
        await app.DisposeAsync();
    }
}

/// <summary>
/// The start hook of the host for the desktop shell: binds <c>http://127.0.0.1:{Port}</c> (port 0 picks a free one), requires the token (header <c>X-Kariera-Token</c> or the cookie
/// set by <c>/?token=…</c>) on every request and returns once Kestrel is listening. Real mode unless <c>Kariera:Mode</c> says otherwise.
/// </summary>
public static class KarieraHost
{
    public static async Task<RunningKarieraHost> StartAsync(KarieraHostOptions options, string[]? extraArgs = null, CancellationToken ct = default)
    {
        var args = new List<string> { $"--urls=http://127.0.0.1:{options.Port}", $"--{HostApp.TokenSetting}={options.AccessToken}" };
        if (!string.IsNullOrEmpty(options.DataDir)) args.Add($"--Kariera:DataDir={options.DataDir}");
        args.AddRange(extraArgs ?? []);
        var platform = options.Platform ?? new PlatformServices();
        var app = HostApp.Create([.. args], (services, configuration) => services.AddKarieraServices(configuration, platform));
        await app.StartAsync(ct);
        var bound = new Uri(app.Urls.First(u => u.StartsWith("http://127.0.0.1", StringComparison.Ordinal)));
        return new RunningKarieraHost(app, bound, options.AccessToken);
    }
}
