using System.Reflection;
using Kariera.Updates;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kariera.Host.Composition;

/// <summary>
/// Registers the in-app updater. Configuration: <c>Kariera:Updates:ManifestUrl</c> (empty = disabled, the default), <c>Kariera:Updates:PublicKey</c> (minisign public key text),
/// <c>Kariera:Updates:DownloadHosts</c> (comma-separated extra hosts for the installer), <c>Kariera:Updates:CurrentVersion</c> (override; default is the assembly version).
/// Registered in every mode so the endpoints exist; with no manifest URL nothing touches the network. Everything uses <c>TryAdd</c> so tests can replace the transport and launcher.
/// </summary>
public static class UpdatesRegistration
{
    public const string HttpClientName = "kariera-updates";

    public static UpdateOptions OptionsFrom(IConfiguration c) => new()
    {
        ManifestUrl = c["Kariera:Updates:ManifestUrl"]?.Trim() ?? "",
        PublicKey = c["Kariera:Updates:PublicKey"]?.Trim() ?? "",
        DownloadHosts = (c["Kariera:Updates:DownloadHosts"] ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
    };

    public static SemVer InstalledVersion(IConfiguration c)
    {
        if (c["Kariera:Updates:CurrentVersion"] is { Length: > 0 } v) return SemVer.ParseInstalled(v);
        var asm = Assembly.GetEntryAssembly() ?? typeof(UpdatesRegistration).Assembly;
        return SemVer.ParseInstalled(asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? asm.GetName().Version?.ToString());
    }

    public static IServiceCollection AddKarieraUpdates(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(OptionsFrom(configuration));
        // A plain GET client: no cookies, no redirects (a redirect could leave the allowed hosts), no default headers.
        services.AddHttpClient(HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false, UseProxy = true });
        services.TryAddSingleton<IUpdateTransport>(sp => new HttpUpdateTransport(sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName)));
        services.TryAddSingleton<IInstallerLauncher>(_ => OperatingSystem.IsWindows() ? new WindowsInstallerLauncher() : new FakeInstallerLauncher());
        services.TryAddSingleton(sp => new UpdateChecker(sp.GetRequiredService<UpdateOptions>(), sp.GetRequiredService<IUpdateTransport>(), InstalledVersion(configuration)));
        services.TryAddSingleton(sp => new InstallerDownloader(sp.GetRequiredService<UpdateOptions>(), sp.GetRequiredService<IUpdateTransport>()));
        services.TryAddSingleton<UpdateService>();
        return services;
    }
}
