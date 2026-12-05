using Kariera.Core.Abstractions;
using Kariera.Host.Services;
using Kariera.Host.Stubs;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kariera.Host.Composition;

/// <summary>
/// The only place where the host's services are bound to implementations. Today every service is an in-memory stub with deterministic synthetic demo data
/// (clearly named <c>Stub*</c>, in <c>Kariera.Host/Stubs</c>). The integrator replaces this call in <c>Program.cs</c> with a composition that registers the real modules:
/// ILicenseService, ISettingsService, IProfileService, IFactsService, IDirectionsService, IOffersService, IDocumentsService, IApplicationsService, IInterviewPrepService, ISearchService, IWipeService.
/// </summary>
public static class StubServicesRegistration
{
    public static IServiceCollection AddStubServices(this IServiceCollection services)
    {
        services.TryAddSingleton<IClock, SystemClock>();
        services.AddSingleton(DemoData.Load());
        services.AddSingleton<StubLedger>();
        services.AddStub<ILicenseService, StubLicenseService>();
        services.AddStub<ISettingsService, StubSettingsService>();
        services.AddStub<IProfileService, StubProfileService>();
        services.AddStub<IContactService, StubContactService>();
        services.AddStub<IFactsService, StubFactsService>();
        services.AddStub<IDirectionsService, StubDirectionsService>();
        services.AddStub<IOffersService, StubOffersService>();
        services.AddStub<IDocumentsService, StubDocumentsService>();
        services.AddStub<IApplicationsService, StubApplicationsService>();
        services.AddStub<IInterviewPrepService, StubInterviewPrepService>();
        services.AddStub<ISearchService, StubSearchService>();
        services.AddSingleton<IWipeService, StubWipeService>();
        services.AddSingleton<IStubResettable>(sp => sp.GetRequiredService<StubLedger>());
        return services;
    }

    // One instance per stub, visible as its interface, as its concrete type (other stubs need it) and as IStubResettable (the wipe resets all of them).
    private static void AddStub<TService, TStub>(this IServiceCollection services) where TService : class where TStub : class, TService, IStubResettable
    {
        services.AddSingleton<TStub>();
        services.AddSingleton<TService>(sp => sp.GetRequiredService<TStub>());
        services.AddSingleton<IStubResettable>(sp => sp.GetRequiredService<TStub>());
    }
}
