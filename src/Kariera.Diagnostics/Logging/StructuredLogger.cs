using Kariera.Core.Abstractions;

namespace Kariera.Diagnostics.Logging;

/// <summary>
/// The only way to log. The signature is the schema: event id, severity, module, error code, duration. An exception is logged by its type only (<see cref="LogEventSchema.ExceptionCode"/>);
/// its message and stack trace are not read. A call that is not on the whitelist is counted in <see cref="Rejected"/> and nothing is written.
/// </summary>
public sealed class StructuredLogger(IClock clock, params ILogEventSink[] sinks)
{
    private int _rejected;

    /// <summary>How many calls were refused by the schema (a programming error to fix, never user content that was stored).</summary>
    public int Rejected => Volatile.Read(ref _rejected);

    public bool Write(string eventId, LogSeverity level, string module, string? errorCode = null, long? durationMs = null)
    {
        var e = LogEventSchema.TryCreate(clock.UtcNow, eventId, level, module, errorCode, durationMs, out _);
        if (e is null) { Interlocked.Increment(ref _rejected); return false; }
        foreach (var s in sinks)
            try { s.Write(e); } catch (Exception) { /* a sink must not break the caller */ }
        return true;
    }

    public bool Info(string eventId, string module, long? durationMs = null) => Write(eventId, LogSeverity.Info, module, null, durationMs);

    /// <summary>An error event whose code is the exception's type name. The message is never read.</summary>
    public bool Failure(string eventId, string module, Exception error, long? durationMs = null) =>
        Write(eventId, LogSeverity.Error, module, LogEventSchema.ExceptionCode(error), durationMs);
}
