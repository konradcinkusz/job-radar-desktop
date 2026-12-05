using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kariera.Diagnostics.Logging;

/// <summary>Receives validated events. A sink never throws: logging must not break the app.</summary>
public interface ILogEventSink
{
    void Write(LogEvent e);
}

/// <summary>The one JSON shape of an event, shared by the file and the pack.</summary>
public static class LogEventJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(LogEvent e) => JsonSerializer.Serialize(e, Options);

    /// <summary>Parses a line written by <see cref="Serialize"/>; a line that is not on the whitelist schema is dropped (null).</summary>
    public static LogEvent? TryParse(string line)
    {
        try
        {
            var e = JsonSerializer.Deserialize<LogEvent>(line, Options);
            return e is null ? null : LogEventSchema.TryCreate(e.At, e.EventId, e.Level, e.Module, e.ErrorCode, e.DurationMs, out _);
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>Keeps the most recent events in memory (the source of the support pack). The capacity is a hard cap.</summary>
public sealed class RingBufferSink : ILogEventSink
{
    public const int DefaultCapacity = 500;
    private readonly LogEvent?[] _items;
    private readonly object _gate = new();
    private int _next, _count;

    public RingBufferSink(int capacity = DefaultCapacity) => _items = new LogEvent?[Math.Clamp(capacity, 1, 5000)];

    public int Capacity => _items.Length;

    public void Write(LogEvent e)
    {
        lock (_gate)
        {
            _items[_next] = e;
            _next = (_next + 1) % _items.Length;
            if (_count < _items.Length) _count++;
        }
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<LogEvent> Snapshot()
    {
        lock (_gate)
        {
            var list = new List<LogEvent>(_count);
            for (var i = 0; i < _count; i++) list.Add(_items[(_next - _count + i + _items.Length * 2) % _items.Length]!);
            return list;
        }
    }

    public void Clear()
    {
        lock (_gate) { Array.Clear(_items); _next = 0; _count = 0; }
    }
}

/// <summary>
/// Rolling log files in one folder (<c>%LOCALAPPDATA%/Kariera/Logs</c> in the app): <c>kariera.log</c> is appended to; when it would exceed <see cref="MaxFileBytes"/> it becomes <c>kariera.1.log</c>
/// and the older ones move up, at most <see cref="MaxFiles"/> files, so the folder never exceeds <c>MaxFileBytes * MaxFiles</c>. Each line is one whitelisted event as JSON.
/// </summary>
public sealed class RollingFileSink : ILogEventSink
{
    public const string BaseName = "kariera";
    public const long DefaultMaxFileBytes = 256 * 1024;
    public const int DefaultMaxFiles = 3;
    private readonly object _gate = new();

    public RollingFileSink(string directory, long maxFileBytes = DefaultMaxFileBytes, int maxFiles = DefaultMaxFiles)
    {
        Directory = directory;
        MaxFileBytes = Math.Max(1024, maxFileBytes);
        MaxFiles = Math.Clamp(maxFiles, 1, 20);
    }

    public string Directory { get; }
    public long MaxFileBytes { get; }
    public int MaxFiles { get; }

    private string PathOf(int index) => Path.Combine(Directory, index == 0 ? $"{BaseName}.log" : $"{BaseName}.{index}.log");

    public void Write(LogEvent e)
    {
        var line = LogEventJson.Serialize(e) + "\n";
        try
        {
            lock (_gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                var current = new FileInfo(PathOf(0));
                if (current.Exists && current.Length + line.Length > MaxFileBytes) Roll();
                File.AppendAllText(PathOf(0), line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a full or locked disk must not break the app */ }
    }

    private void Roll()
    {
        var last = PathOf(MaxFiles - 1);
        if (File.Exists(last)) File.Delete(last);
        for (var i = MaxFiles - 2; i >= 0; i--)
            if (File.Exists(PathOf(i))) File.Move(PathOf(i), PathOf(i + 1), overwrite: true);
    }

    /// <summary>Events from the files, oldest first, at most <paramref name="max"/> of the newest ones. Lines that are not on the schema are skipped.</summary>
    public IReadOnlyList<LogEvent> ReadRecent(int max)
    {
        var events = new List<LogEvent>();
        lock (_gate)
            for (var i = MaxFiles - 1; i >= 0; i--)
            {
                if (!File.Exists(PathOf(i))) continue;
                try { foreach (var line in File.ReadLines(PathOf(i))) if (LogEventJson.TryParse(line) is { } ev) events.Add(ev); }
                catch (IOException) { }
            }
        return events.Count <= max ? events : events.GetRange(events.Count - max, max);
    }

    /// <summary>Deletes every log file. Used by "delete everything" and by the user from the support page.</summary>
    public void Purge()
    {
        lock (_gate)
        {
            if (!System.IO.Directory.Exists(Directory)) return;
            foreach (var f in System.IO.Directory.EnumerateFiles(Directory, $"{BaseName}*.log"))
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
