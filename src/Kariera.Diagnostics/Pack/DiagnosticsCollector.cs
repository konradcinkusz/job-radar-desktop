using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kariera.Core.Abstractions;
using Kariera.Diagnostics.Logging;
using Kariera.Pseudonymization;

namespace Kariera.Diagnostics.Pack;

/// <summary>One file of the pack, shown to the user as it will be saved.</summary>
public sealed record DiagnosticsItem(string Id, string FileName, string Content);

/// <summary>What the user sees before saving: the files with their full content and the size of the ZIP.</summary>
public sealed record DiagnosticsPreview(string FileName, IReadOnlyList<DiagnosticsItem> Items, int ZipBytes);

/// <summary>The ZIP to save. The app never uploads it; the user saves it and sends it themselves.</summary>
public sealed record DiagnosticsPack(string FileName, IReadOnlyList<DiagnosticsItem> Items, byte[] Zip);

/// <summary>Thrown when a file about to be packed holds something that looks like personal data or free text. Names the file and the kind, never the value.</summary>
public sealed class DiagnosticsLeakException(string file, string reason) : Exception($"The diagnostics file '{file}' was blocked: {reason}.")
{
    public string File { get; } = file;
    public string Reason { get; } = reason;
}

/// <summary>
/// Builds the support pack. It holds versions, configuration flags, module health, credit numbers, counts, portal configuration state and the whitelisted log events, nothing else.
/// Two guards enforce that in code, not by convention: the pack is made of typed values (no free-text field exists), and <see cref="PackLeakGuard"/> scans every string of every file
/// with the identifier detectors of <c>Kariera.Pseudonymization</c> before anything is returned. The preview and the export come from the same builder, so what the user sees is what is saved.
/// </summary>
public sealed class DiagnosticsCollector(IDiagnosticsSnapshotSource source, RingBufferSink log, IClock clock, IProxyHealthProbe? probe = null)
{
    /// <summary>The ZIP never exceeds this many bytes; old log events are dropped first.</summary>
    public const int MaxZipBytes = 128 * 1024;
    public const int MaxUncompressedBytes = 512 * 1024;
    public const string SchemaVersion = "1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<DiagnosticsPreview> PreviewAsync(CancellationToken ct = default)
    {
        var pack = await BuildAsync(checkProxy: false, ct);
        return new DiagnosticsPreview(pack.FileName, pack.Items, pack.Zip.Length);
    }

    public async Task<DiagnosticsPack> BuildAsync(bool checkProxy, CancellationToken ct = default)
    {
        var snapshot = await source.CaptureAsync(ct);
        if (checkProxy && probe is not null)
        {
            HealthResult result;
            try { result = await probe.CheckAsync(ct); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { result = new HealthResult(HealthState.Failed, ErrorCode: "exc.timeout"); }
            catch (Exception e) when (e is not OperationCanceledException) { result = new HealthResult(HealthState.Failed, ErrorCode: LogEventSchema.ExceptionCode(e)); }
            snapshot = snapshot with { Health = snapshot.Health with { Proxy = result } };
        }

        var events = log.Snapshot().ToList();
        while (true)
        {
            var items = Items(snapshot, events);
            var zip = Zip(items);
            var fits = zip.Length <= MaxZipBytes && items.Sum(i => Encoding.UTF8.GetByteCount(i.Content)) <= MaxUncompressedBytes;
            if (!fits && events.Count > 0) { events.RemoveRange(0, Math.Max(1, events.Count / 4)); continue; }
            if (!fits) throw new DiagnosticsLeakException("pack", "the pack is larger than its cap");
            foreach (var item in items) PackLeakGuard.Check(item);
            return new DiagnosticsPack($"kariera-diagnostics-{clock.UtcNow:yyyyMMdd-HHmm}.zip", items, zip);
        }
    }

    private List<DiagnosticsItem> Items(DiagnosticsSnapshot s, IReadOnlyList<LogEvent> events)
    {
        var items = new List<DiagnosticsItem>
        {
            new("environment", "environment.json", Serialize(s.Environment)),
            new("config", "config.json", Serialize(s.Config)),
            new("health", "health.json", Serialize(new { store = s.Health.Store, proxy = s.Health.Proxy, gatewayReachable = s.Health.GatewayReachable })),
            new("credits", "credits.json", Serialize(s.Credits)),
            new("counts", "counts.json", Serialize(s.Counts)),
            new("portals", "portal-config.json", Serialize(new { version = s.Portals.Version, issuedAt = s.Portals.IssuedAt, portalCount = s.Portals.PortalCount, killSwitch = new { vendorDisabled = s.Portals.VendorDisabled, active = s.Portals.VendorDisabled.Count > 0 } })),
            new("log", "log-events.jsonl", string.Concat(events.Select(e => LogEventJson.Serialize(e) + "\n"))),
        };
        var manifest = new { schema = SchemaVersion, createdAt = clock.UtcNow, files = items.Select(i => i.FileName).ToArray(), logEvents = events.Count };
        items.Insert(0, new DiagnosticsItem("manifest", "manifest.json", Serialize(manifest)));
        return items;
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json) + "\n";

    private byte[] Zip(IReadOnlyList<DiagnosticsItem> items)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var item in items)
            {
                var entry = zip.CreateEntry(item.FileName, CompressionLevel.Optimal);
                entry.LastWriteTime = clock.UtcNow;
                using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                w.Write(item.Content);
            }
        return ms.ToArray();
    }
}

/// <summary>
/// The last line of defence. Walks every JSON string and property name of a file and refuses it when a string is long (free text), holds an at sign, or contains an identifier found by the
/// detectors of <c>Kariera.Pseudonymization</c> (PESEL, NIP, REGON, IBAN, phone, e-mail, ID card, plate, case numbers). Numbers are not scanned: an integer carries no name or address.
/// </summary>
public static class PackLeakGuard
{
    public const int MaxStringLength = 128;

    /// <summary>Throws <see cref="DiagnosticsLeakException"/> when the file is not clean. <paramref name="forbiddenLiterals"/> are extra strings that must not appear (tests pass the synthetic profile).</summary>
    public static void Check(DiagnosticsItem item, IReadOnlyCollection<string>? forbiddenLiterals = null)
    {
        var documents = item.FileName.EndsWith(".jsonl", StringComparison.Ordinal) ? item.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries) : [item.Content];
        foreach (var text in documents)
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(text); }
            catch (JsonException) { throw new DiagnosticsLeakException(item.FileName, "not valid JSON"); }
            using (doc) Walk(doc.RootElement, item.FileName, forbiddenLiterals);
        }
    }

    private static void Walk(JsonElement e, string file, IReadOnlyCollection<string>? forbidden)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String: CheckString(e.GetString() ?? "", file, forbidden); break;
            case JsonValueKind.Array: foreach (var x in e.EnumerateArray()) Walk(x, file, forbidden); break;
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject()) { CheckString(p.Name, file, forbidden); Walk(p.Value, file, forbidden); }
                break;
        }
    }

    private static void CheckString(string s, string file, IReadOnlyCollection<string>? forbidden)
    {
        if (s.Length > MaxStringLength) throw new DiagnosticsLeakException(file, "a string is longer than a code or version can be");
        if (s.Contains('@')) throw new DiagnosticsLeakException(file, "a string contains an at sign");
        if (IdentifierDetector.Detect(s).FirstOrDefault() is { } hit) throw new DiagnosticsLeakException(file, $"a string looks like a personal identifier ({hit.Kind})");
        if (forbidden is not null && forbidden.Any(f => f.Length > 0 && s.Contains(f, StringComparison.OrdinalIgnoreCase)))
            throw new DiagnosticsLeakException(file, "a string contains content that must never be in a pack");
    }
}
