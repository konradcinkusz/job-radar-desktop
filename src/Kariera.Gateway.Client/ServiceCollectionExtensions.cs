using Kariera.Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kariera.Gateway.Client;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="HttpGatewayClient"/> as <see cref="IGatewayClient"/> and <see cref="IPortalConfigClient"/> (singleton, one named HttpClient).
    /// The host must register <see cref="ILicenseTokenProvider"/> and <see cref="IConsentProvider"/> itself (there is deliberately no default: a default
    /// consent would defeat the gate). <see cref="ICreditsSink"/> and <see cref="IKnownEntitiesProvider"/> default to no-ops.
    /// </summary>
    public static IServiceCollection AddKarieraGateway(this IServiceCollection services, Action<GatewayOptions> configure)
    {
        var options = new GatewayOptions();
        configure(options);
        services.TryAddSingleton(options);
        services.TryAddSingleton<ICreditsSink, NullCreditsSink>();
        services.TryAddSingleton<IKnownEntitiesProvider, NoKnownEntities>();
        services.AddHttpClient(HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan); // per-attempt timeout is GatewayOptions.AttemptTimeout
        services.TryAddSingleton(sp => new HttpGatewayClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName),
            sp.GetRequiredService<GatewayOptions>(),
            sp.GetRequiredService<ILicenseTokenProvider>(),
            sp.GetRequiredService<IConsentProvider>(),
            sp.GetRequiredService<ICreditsSink>(),
            sp.GetRequiredService<IKnownEntitiesProvider>()));
        services.TryAddSingleton<IGatewayClient>(sp => sp.GetRequiredService<HttpGatewayClient>());
        services.TryAddSingleton<IPortalConfigClient>(sp => sp.GetRequiredService<HttpGatewayClient>());
        return services;
    }

    /// <summary>Name of the HttpClient used by the gateway client; a host or test may configure its primary handler by this name.</summary>
    public const string HttpClientName = "Kariera.Gateway";
}
