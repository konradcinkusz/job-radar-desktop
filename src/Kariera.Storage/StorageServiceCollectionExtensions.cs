using Kariera.Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kariera.Storage;

public static class StorageServiceCollectionExtensions
{
    /// <summary>Registers the encrypted SQLite store as the singleton <see cref="IKarieraStore"/> (also resolvable as <see cref="SqliteKarieraStore"/> for export/import) together with the given key protector.</summary>
    public static IServiceCollection AddKarieraStorage(this IServiceCollection services, string path, IKeyProtector protector)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(protector);
        services.TryAddSingleton<IClock, SystemClock>();
        services.AddSingleton(protector);
        services.AddSingleton(sp => new SqliteKarieraStore(path, sp.GetRequiredService<IKeyProtector>(), sp.GetRequiredService<IClock>()));
        services.AddSingleton<IKarieraStore>(sp => sp.GetRequiredService<SqliteKarieraStore>());
        return services;
    }
}
