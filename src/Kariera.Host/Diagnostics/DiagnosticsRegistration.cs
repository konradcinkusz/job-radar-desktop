using Kariera.Core.Abstractions;
using Kariera.Diagnostics.Logging;
using Kariera.Diagnostics.Pack;
using Kariera.Host.Composition;
using Kariera.Host.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kariera.Host.Diagnostics;

/// <summary>
/// Where the structured log goes. <c>Kariera:LogDir</c> sets the folder (and turns file logging on); in Real mode the default is the <c>Logs</c> folder next to the data folder
/// (<c>%LOCALAPPDATA%\Kariera\Logs</c>). Demo mode keeps events in memory only unless a folder is configured, so tests and UI work leave no files behind.
/// </summary>
public sealed record DiagnosticsOptions(string? LogDirectory)
{
    public bool FileLogging => LogDirectory is not null;

    public static DiagnosticsOptions From(IConfiguration c)
    {
        if (c["Kariera:LogDir"] is { Length: > 0 } dir) return new DiagnosticsOptions(dir);
        var options = KarieraOptions.From(c);
        return options.Mode == HostMode.Demo ? new DiagnosticsOptions((string?)null) : new DiagnosticsOptions(Path.GetFullPath(Path.Combine(options.DataDir, "..", "Logs")));
    }
}

public static class DiagnosticsRegistration
{
    /// <summary>
    /// Registers the whitelisted logger (ring buffer plus rolling file), the support-pack collector and its host adapters. Call it after the composition: it keeps a snapshot source or health probe
    /// that the composition already registered, and it wraps whatever <see cref="IWipeService"/> is registered so that "delete everything" deletes the logs too.
    /// </summary>
    public static IServiceCollection AddKarieraDiagnostics(this IServiceCollection services, IConfiguration configuration)
    {
        var options = DiagnosticsOptions.From(configuration);
        services.AddSingleton(options);
        services.TryAddSingleton<IClock, SystemClock>();
        services.AddSingleton(_ =>
        {
            var ring = new RingBufferSink();
            var file = options.LogDirectory is null ? null : new RollingFileSink(options.LogDirectory);
            // After a restart the ring starts from what the files remember.
            if (file is not null) foreach (var e in file.ReadRecent(ring.Capacity)) ring.Write(e);
            return new LogSinks(ring, file);
        });
        services.AddSingleton(sp =>
        {
            var sinks = sp.GetRequiredService<LogSinks>();
            return new StructuredLogger(sp.GetRequiredService<IClock>(), sinks.File is null ? [sinks.Ring] : [sinks.Ring, sinks.File]);
        });
        services.TryAddSingleton<IDiagnosticsSnapshotSource, HostDiagnosticsSource>();
        services.TryAddSingleton<IProxyHealthProbe>(sp => new HttpProxyHealthProbe(KarieraOptions.From(sp.GetRequiredService<IConfiguration>())));
        services.AddSingleton(sp => new DiagnosticsCollector(sp.GetRequiredService<IDiagnosticsSnapshotSource>(), sp.GetRequiredService<LogSinks>().Ring,
            sp.GetRequiredService<IClock>(), sp.GetService<IProxyHealthProbe>()));
        WrapWipe(services);
        return services;
    }

    private static void WrapWipe(IServiceCollection services)
    {
        var inner = services.LastOrDefault(d => d.ServiceType == typeof(IWipeService));
        if (inner is null) return;
        services.Remove(inner);
        services.Add(new ServiceDescriptor(typeof(IWipeService), sp =>
        {
            var wrapped = inner.ImplementationInstance ?? inner.ImplementationFactory?.Invoke(sp) ?? ActivatorUtilities.CreateInstance(sp, inner.ImplementationType!);
            return new LogPurgingWipeService((IWipeService)wrapped, sp.GetRequiredService<LogSinks>());
        }, inner.Lifetime));
    }

    /// <summary>The request log (warnings, errors, slow calls) and the start event. One line in <c>HostApp</c>.</summary>
    public static IApplicationBuilder UseKarieraDiagnostics(this WebApplication app)
    {
        var logger = app.Services.GetRequiredService<StructuredLogger>();
        app.Lifetime.ApplicationStarted.Register(() => logger.Info("host.start", "host"));
        return app.UseMiddleware<RequestLogMiddleware>();
    }
}

/// <summary>The ring buffer and the optional log files, as one thing the host can empty.</summary>
public sealed record LogSinks(RingBufferSink Ring, RollingFileSink? File)
{
    public void Purge()
    {
        Ring.Clear();
        File?.Purge();
    }
}

/// <summary>"Delete everything" also deletes the logs. The data is wiped first; the logs are purged even when that fails, and no event about the wipe is written.</summary>
internal sealed class LogPurgingWipeService(IWipeService inner, LogSinks logs) : IWipeService
{
    public async Task WipeAsync(CancellationToken ct = default)
    {
        try { await inner.WipeAsync(ct); }
        finally { logs.Purge(); }
    }
}
