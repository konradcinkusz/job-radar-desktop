using Kariera.Core.Abstractions;
using Kariera.Documents;
using Kariera.Gateway.Client;
using Kariera.Host.Real;
using Kariera.Host.Services;
using Kariera.Offers.Identity;
using Kariera.Offers.Import;
using Kariera.Offers.Ranking;
using Kariera.Offers.Scoring;
using Kariera.Offers.Search;
using Kariera.Profile.Directions;
using Kariera.Profile.Facts;
using Kariera.Profile.Import;
using Kariera.Profile.Interview;
using Kariera.Profile.Safety;
using Kariera.Storage;
using Kariera.Tracking;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kariera.Host.Composition;

/// <summary>
/// The one place that binds the host's service interfaces to the real modules (storage, gateway client, profile, facts, directions, documents, offers, search, tracking),
/// and to the stubs in <see cref="HostMode.Demo"/>. The mode comes from <c>Kariera:Mode</c> (<c>Real</c> by default).
/// Interface mismatches between the host's service contracts and the module APIs are adapted in <c>Kariera.Host/Real</c>, never inside the modules.
/// </summary>
public static class RealServices
{
    /// <summary>Registers the services for the configured mode. <paramref name="platform"/> carries what only the desktop shell can supply (PDF renderer, browser driver).</summary>
    public static IServiceCollection AddKarieraServices(this IServiceCollection services, IConfiguration configuration, PlatformServices? platform = null)
    {
        var options = KarieraOptions.From(configuration);
        services.AddSingleton(options);
        return options.Mode == HostMode.Demo ? services.AddStubServices() : services.AddRealServices(options, configuration, platform ?? new PlatformServices());
    }

    private static IServiceCollection AddRealServices(this IServiceCollection services, KarieraOptions options, IConfiguration configuration, PlatformServices platform)
    {
        services.TryAddSingleton<IClock, SystemClock>();
        services.AddSingleton(platform);

        // Storage: SQLite with AES-GCM per document, the data key wrapped by DPAPI on Windows (a file protector elsewhere, development only).
        services.AddKarieraStorage(options.DatabasePath, !options.ForceFileKeyProtector && OperatingSystem.IsWindows() ? new DpapiKeyProtector() : new FileKeyProtector());

        // Gateway: pseudonymise, one catalogue step, restore. Licence key and consent come from the store; credits are cached from every reply.
        services.AddSingleton<CreditsCache>();
        services.AddSingleton<ICreditsSink>(sp => sp.GetRequiredService<CreditsCache>());
        services.AddSingleton<ILicenseTokenProvider, StoreLicenseTokenProvider>();
        services.AddSingleton<IConsentProvider, StoreConsentProvider>();
        services.AddSingleton<IKnownEntitiesProvider, StoreKnownEntities>();
        services.AddKarieraGateway(g => g.BaseUrl = options.GatewayBaseUrl);

        // Shell-provided engines, with fallbacks for a headless run.
        services.AddSingleton<IPdfRenderer, LazyPdfRenderer>();
        services.AddSingleton<IBrowserDriver, LazyBrowserDriver>();

        // Profile, facts, directions.
        services.AddSingleton(_ => InterviewSchemaLoader.LoadEmbedded());
        services.AddSingleton<SafetyScreen>();
        services.AddSingleton(sp => new InterviewEngine(sp.GetRequiredService<InterviewSchema>(), sp.GetRequiredService<SafetyScreen>()));
        services.AddSingleton<CvImporter>();
        services.AddSingleton<FactExtractor>();
        services.AddSingleton<FactApprovalService>();
        services.AddSingleton<IOccupationCatalog, EmbeddedOccupationCatalog>();
        services.AddSingleton(sp => new DirectionService(sp.GetRequiredService<IOccupationCatalog>(), sp.GetRequiredService<IGatewayClient>()));

        // Documents.
        services.AddSingleton<DocumentVersionService>();
        services.AddSingleton<CvTailor>();
        services.AddSingleton<CoverLetterService>();

        // Offers and search. The portal list is the embedded one; a remote list is accepted only with a valid minisign signature from the configured vendor key.
        services.AddSingleton<OfferRepository>();
        services.AddSingleton<OfferImporter>();
        services.AddSingleton<OfferScorer>();
        services.AddSingleton<TodayRanker>();
        services.AddSingleton<IPortalConfigVerifier>(options.PortalConfigPublicKey.Length > 0 ? new MinisignPortalConfigVerifier(options.PortalConfigPublicKey) : new RejectingPortalConfigVerifier());
        services.AddSingleton(sp => new PortalConfigProvider(sp.GetRequiredService<IPortalConfigVerifier>()));
        services.AddSingleton<PortalSwitches>();
        services.AddSingleton<PortalRegistry>();
        services.AddSingleton<SearchUsage>();
        services.TryAddSingleton<IDelay, RealDelay>();
        services.AddSingleton(PortalAdapters.CreateAll());
        services.AddSingleton(AtsAdapters.CreateAll());
        services.AddHttpClient(HttpClientFetcher.ClientName);
        services.AddSingleton<IHttpFetcher, HttpClientFetcher>();
        services.AddSingleton(AtsBoards.From(configuration));
        services.AddSingleton(ScheduledSearchOptions.From(configuration));
        services.AddSingleton<BrowserSearchRunner>(sp => new BrowserSearchRunner(sp.GetRequiredService<IBrowserDriver>(), sp.GetRequiredService<PortalRegistry>(),
            sp.GetRequiredService<IReadOnlyList<IPortalAdapter>>(), sp.GetRequiredService<SearchUsage>(), sp.GetRequiredService<IClock>(), sp.GetRequiredService<IDelay>(),
            scheduledSearchAllowed: _ => Task.FromResult(sp.GetRequiredService<ScheduledSearchOptions>().Enabled)));
        services.AddSingleton<AtsSearchService>(sp => new AtsSearchService(sp.GetRequiredService<IHttpFetcher>(), sp.GetRequiredService<PortalRegistry>(),
            sp.GetRequiredService<IReadOnlyList<IAtsAdapter>>(), sp.GetRequiredService<SearchUsage>(), sp.GetRequiredService<IClock>(), sp.GetRequiredService<IDelay>()));
        services.AddSingleton<PortalConfigRefresher>();

        // Tracking.
        services.AddSingleton<ApplicationRegistry>();
        services.AddSingleton<InterviewPrepService>();

        // Host adapters: the service interfaces the UI talks to.
        services.AddSingleton<HostData>();
        services.AddSingleton<OfferEvaluations>();
        services.AddSingleton<ILicenseService, RealLicenseService>();
        services.AddSingleton<ISettingsService, RealSettingsService>();
        services.AddSingleton<IProfileService, RealProfileService>();
        services.AddSingleton<ContactStore>();
        services.AddSingleton<IContactService, RealContactService>();
        services.AddSingleton<IFactsService, RealFactsService>();
        services.AddSingleton<IDirectionsService, RealDirectionsService>();
        services.AddSingleton<IOffersService, RealOffersService>();
        services.AddSingleton<IDocumentsService, RealDocumentsService>();
        services.AddSingleton<IApplicationsService, RealApplicationsService>();
        services.AddSingleton<IInterviewPrepService, RealInterviewPrepService>();
        services.AddSingleton<ISearchService, RealSearchService>();
        services.AddSingleton(sp => new ScheduledSearchService(sp.GetRequiredService<IKarieraStore>(), sp.GetRequiredService<ILicenseService>(), sp.GetRequiredService<ISettingsService>(),
            sp.GetRequiredService<BrowserSearchRunner>(), sp.GetRequiredService<OfferRepository>(), sp.GetRequiredService<OfferEvaluations>(), sp.GetRequiredService<IClock>(),
            sp.GetRequiredService<ScheduledSearchOptions>()));
        services.AddHostedService(sp => sp.GetRequiredService<ScheduledSearchService>());
        services.AddSingleton<IWipeService, RealWipeService>();
        return services;
    }
}
