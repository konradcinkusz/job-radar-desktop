using System.Text.RegularExpressions;

namespace Kariera.Diagnostics.Logging;

/// <summary>Severity of a log event. Nothing below <see cref="Info"/> is kept.</summary>
public enum LogSeverity { Info, Warning, Error }

/// <summary>
/// One structured log event. The schema is a whitelist: a stable event id, a severity, the module, an optional stable error code, an optional duration and the time.
/// There is no message field, so there is nowhere for user content to go. Create events with <see cref="LogEventSchema.TryCreate"/>, which rejects anything that is not a code.
/// </summary>
public sealed record LogEvent(DateTimeOffset At, string EventId, LogSeverity Level, string Module, string? ErrorCode, long? DurationMs);

/// <summary>
/// The whitelist. An id, module or error code is a short lower-case token (letters, digits, dot, dash, underscore, starting with a letter), never a sentence:
/// a space, a quote, an at sign or a long string fails, so free text and exception messages cannot be logged by accident.
/// </summary>
public static partial class LogEventSchema
{
    public const int MaxTokenLength = 48;
    public const long MaxDurationMs = 24L * 60 * 60 * 1000;

    [GeneratedRegex(@"^[a-z][a-z0-9._\-]{0,47}$", RegexOptions.CultureInvariant)] private static partial Regex Token();
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,47}$", RegexOptions.CultureInvariant)] private static partial Regex TypeName();

    public static bool IsToken(string? value) => value is not null && Token().IsMatch(value);

    /// <summary>The error code of an exception: its type name only, never its message (a message may embed content). Types whose name is not a plain identifier become <c>exc.unknown</c>.</summary>
    public static string ExceptionCode(Exception e)
    {
        var name = e.GetType().Name;
        return TypeName().IsMatch(name) ? "exc." + name.ToLowerInvariant() : "exc.unknown";
    }

    /// <summary>The event, or null (with the reason) when a field is not on the whitelist. The caller drops the event; it is never written in a changed form.</summary>
    public static LogEvent? TryCreate(DateTimeOffset at, string? eventId, LogSeverity level, string? module, string? errorCode, long? durationMs, out string? reason)
    {
        reason = null;
        if (!IsToken(eventId)) reason = "event_id";
        else if (!IsToken(module)) reason = "module";
        else if (errorCode is not null && !IsToken(errorCode)) reason = "error_code";
        else if (!Enum.IsDefined(level)) reason = "level";
        else if (durationMs is < 0 or > MaxDurationMs) reason = "duration";
        return reason is null ? new LogEvent(at, eventId!, level, module!, errorCode, durationMs) : null;
    }
}
