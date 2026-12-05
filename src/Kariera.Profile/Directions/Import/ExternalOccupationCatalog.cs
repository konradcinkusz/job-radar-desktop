using System.Text;
using System.Text.Json;

namespace Kariera.Profile.Directions.Import;

/// <summary>
/// Loads an occupation pack (<c>pack.json</c>) from a folder and validates it. Use <see cref="TryLoad"/> to get the issues instead of an exception.
/// The file is size-limited, read as UTF-8 and never fetched from the network.
/// </summary>
public sealed class ExternalOccupationCatalog : IOccupationCatalog
{
    public const string PackFileName = "pack.json";
    public const long MaxPackBytes = 8L * 1024 * 1024;

    private readonly Lazy<OccupationPack> _pack;

    public ExternalOccupationCatalog(string folder)
    {
        _pack = new(() =>
        {
            var result = TryLoad(folder);
            return result.Pack ?? throw new OccupationPackException(result.Issues);
        });
    }

    public OccupationPack Load() => _pack.Value;

    /// <summary>Reads and validates the pack in <paramref name="folder"/>. Never throws for bad input; returns the stable issue codes instead.</summary>
    public static PackLoadResult TryLoad(string folder)
    {
        var path = Path.Combine(folder, PackFileName);
        if (!File.Exists(path))
            return Refuse(PackCodes.FileMissing, PackFileName, "not found in the configured folder.");

        try
        {
            if (new FileInfo(path).Length > MaxPackBytes)
                return Refuse(PackCodes.Unreadable, PackFileName, $"larger than {MaxPackBytes} bytes.");

            var json = File.ReadAllText(path, Encoding.UTF8);
            var pack = JsonSerializer.Deserialize<ExternalPack>(json, ExternalPackJson.Read);
            if (pack is null) return Refuse(PackCodes.Unreadable, PackFileName, "the document is empty.");

            var issues = ExternalPackValidator.Validate(pack);
            if (issues.Count > 0) return new PackLoadResult(null, issues);
            return new PackLoadResult(ExternalPackMapper.ToOccupationPack(pack), []);
        }
        catch (JsonException ex)
        {
            return Refuse(PackCodes.Unreadable, PackFileName, $"not valid JSON ({ex.Message}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refuse(PackCodes.Unreadable, PackFileName, "cannot be read.");
        }
    }

    private static PackLoadResult Refuse(string code, string where, string message) =>
        new(null, [new PackIssue(code, where, message)]);
}

/// <summary>The catalog in use after start-up, and how it was chosen. <see cref="Mode"/> is one of the <see cref="OccupationCatalogSelector"/> mode names.</summary>
public sealed record CatalogSelection(IOccupationCatalog Catalog, string Mode, IReadOnlyList<PackIssue> Issues);

/// <summary>
/// Chooses the occupation catalog at app start from <c>Kariera:Occupations:PackPath</c>. An empty path uses the embedded synthetic pack.
/// A configured pack that is missing or invalid is logged with its stable code (first word of each line) and the embedded pack is used instead;
/// the app never starts without occupation data.
/// </summary>
public static class OccupationCatalogSelector
{
    public const string ConfigKey = "Kariera:Occupations:PackPath";
    public const string ModeEmbedded = "embedded";
    public const string ModeExternal = "external";
    public const string ModeFallback = "embedded-fallback";

    public static CatalogSelection Select(string? packPath, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(packPath))
            return new CatalogSelection(new EmbeddedOccupationCatalog(), ModeEmbedded, []);

        var result = ExternalOccupationCatalog.TryLoad(packPath.Trim());
        if (result.Pack is not null)
            return new CatalogSelection(new PreloadedCatalog(result.Pack), ModeExternal, []);

        foreach (var issue in result.Issues)
            log?.Invoke($"{issue.Code} occupation pack rejected ({issue.Where}): {issue.Message} Using the embedded synthetic pack.");
        return new CatalogSelection(new EmbeddedOccupationCatalog(), ModeFallback, result.Issues);
    }

    private sealed class PreloadedCatalog(OccupationPack pack) : IOccupationCatalog
    {
        public OccupationPack Load() => pack;
    }
}
