using Kariera.Core.Abstractions;
using Kariera.Diagnostics.Logging;

namespace Kariera.Diagnostics.Tests;

public sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow => now;
}

public sealed class LoggingTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateTempSubdirectory("kariera-logs-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Theory]
    [InlineData("Jan Kowalski")]                 // free text: a space and capitals
    [InlineData("jan.kowalski@example.com")]     // an e-mail
    [InlineData("44051401359")]                  // starts with a digit
    [InlineData("failed to parse cv of anna")]   // a sentence
    [InlineData("")]
    [InlineData("a-very-long-token-that-goes-on-and-on-and-on-and-on-and-on")]
    public void The_schema_rejects_free_text_in_every_text_field(string text)
    {
        LogEventSchema.TryCreate(Now, text, LogSeverity.Info, "host", null, null, out var r1).ShouldBeNull();
        r1.ShouldBe("event_id");
        LogEventSchema.TryCreate(Now, "api.failed", LogSeverity.Info, text, null, null, out var r2).ShouldBeNull();
        r2.ShouldBe("module");
        if (text.Length > 0)
        {
            LogEventSchema.TryCreate(Now, "api.failed", LogSeverity.Info, "host", text, null, out var r3).ShouldBeNull();
            r3.ShouldBe("error_code");
        }
    }

    [Fact]
    public void The_schema_accepts_codes_and_bounds_the_duration()
    {
        LogEventSchema.TryCreate(Now, "api.refused", LogSeverity.Warning, "offers", "consent_required", 12, out _).ShouldNotBeNull();
        LogEventSchema.TryCreate(Now, "api.refused", LogSeverity.Warning, "offers", "http_404", null, out _).ShouldNotBeNull();
        LogEventSchema.TryCreate(Now, "x", LogSeverity.Info, "host", null, -1, out var r).ShouldBeNull();
        r.ShouldBe("duration");
        LogEventSchema.TryCreate(Now, "x", LogSeverity.Info, "host", null, LogEventSchema.MaxDurationMs + 1, out _).ShouldBeNull();
        LogEventSchema.TryCreate(Now, "x", (LogSeverity)42, "host", null, null, out var bad).ShouldBeNull();
        bad.ShouldBe("level");
    }

    [Fact]
    public void An_event_has_no_field_that_could_hold_a_message()
    {
        var fields = typeof(LogEvent).GetProperties().Select(p => p.Name).Order().ToArray();
        fields.ShouldBe(["At", "DurationMs", "ErrorCode", "EventId", "Level", "Module"]);
    }

    [Fact]
    public void An_exception_is_logged_by_type_only_and_its_message_is_never_read()
    {
        var ring = new RingBufferSink();
        var log = new StructuredLogger(new FixedClock(Now), ring);
        log.Failure("api.failed", "cv", new InvalidOperationException("cannot parse CV of Anna Testowa PESEL 44051401359")).ShouldBeTrue();
        var e = ring.Snapshot().Single();
        e.ErrorCode.ShouldBe("exc.invalidoperationexception");
        LogEventJson.Serialize(e).ShouldNotContain("Anna");
        LogEventJson.Serialize(e).ShouldNotContain("44051401359");
        LogEventSchema.ExceptionCode(new MessageThrowingException()).ShouldBe("exc.messagethrowingexception"); // the message getter was not called
    }

    private sealed class MessageThrowingException : Exception
    {
        public override string Message => throw new InvalidOperationException("the message must not be read");
    }

    [Fact]
    public void A_call_outside_the_whitelist_is_counted_and_writes_nothing()
    {
        var ring = new RingBufferSink();
        var log = new StructuredLogger(new FixedClock(Now), ring);
        log.Write("Parsing CV for Anna", LogSeverity.Info, "cv").ShouldBeFalse();
        log.Write("cv.parsed", LogSeverity.Info, "cv", "anna.testowa@example.com").ShouldBeFalse();
        log.Rejected.ShouldBe(2);
        ring.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public void A_failing_sink_does_not_break_the_caller()
    {
        var ring = new RingBufferSink();
        var log = new StructuredLogger(new FixedClock(Now), new ThrowingSink(), ring);
        log.Info("host.start", "host").ShouldBeTrue();
        ring.Snapshot().Count.ShouldBe(1);
    }

    private sealed class ThrowingSink : ILogEventSink { public void Write(LogEvent e) => throw new IOException(); }

    [Fact]
    public void The_ring_buffer_keeps_only_the_newest_events_up_to_its_capacity()
    {
        var ring = new RingBufferSink(3);
        for (var i = 0; i < 7; i++) ring.Write(new LogEvent(Now, "e" + i, LogSeverity.Info, "host", null, i));
        ring.Snapshot().Select(e => e.EventId).ShouldBe(["e4", "e5", "e6"]);
        new RingBufferSink(1_000_000).Capacity.ShouldBe(5000); // the capacity itself is capped
        ring.Clear();
        ring.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public void The_rolling_file_never_exceeds_its_size_cap()
    {
        var sink = new RollingFileSink(_dir, maxFileBytes: 2048, maxFiles: 3);
        for (var i = 0; i < 2000; i++) sink.Write(new LogEvent(Now, "api.response", LogSeverity.Warning, "offers", "http_404", i));
        var files = Directory.GetFiles(_dir);
        files.Length.ShouldBeLessThanOrEqualTo(3);
        files.ShouldAllBe(f => new FileInfo(f).Length <= 2048);
        Directory.GetFiles(_dir).Select(Path.GetFileName).ShouldAllBe(n => n!.StartsWith("kariera") && n.EndsWith(".log"));
        var recent = sink.ReadRecent(10);
        recent.Count.ShouldBe(10);
        recent[^1].DurationMs.ShouldBe(1999); // the newest event survives, in order
    }

    [Fact]
    public void Lines_that_are_not_on_the_schema_are_ignored_when_the_log_is_read()
    {
        var sink = new RollingFileSink(_dir);
        sink.Write(new LogEvent(Now, "host.start", LogSeverity.Info, "host", null, null));
        File.AppendAllText(Path.Combine(_dir, "kariera.log"), """{"at":"2026-12-05T09:00:00+00:00","eventId":"Jan Kowalski wrote this","level":"info","module":"host"}""" + "\nnot json\n");
        sink.ReadRecent(100).Select(e => e.EventId).ShouldBe(["host.start"]);
    }

    [Fact]
    public void Purge_deletes_every_log_file_and_nothing_else()
    {
        var sink = new RollingFileSink(_dir, maxFileBytes: 1024, maxFiles: 3);
        for (var i = 0; i < 100; i++) sink.Write(new LogEvent(Now, "api.response", LogSeverity.Warning, "offers", "http_404", i));
        File.WriteAllText(Path.Combine(_dir, "keep.txt"), "x");
        sink.Purge();
        Directory.GetFiles(_dir).Select(Path.GetFileName).ShouldBe(["keep.txt"]);
        sink.Purge(); // idempotent
        new RollingFileSink(Path.Combine(_dir, "missing")).Purge();
    }

    [Fact]
    public void An_unwritable_log_folder_does_not_throw()
    {
        var file = Path.Combine(_dir, "blocker");
        File.WriteAllText(file, "x");
        new RollingFileSink(Path.Combine(file, "sub")).Write(new LogEvent(Now, "host.start", LogSeverity.Info, "host", null, null));
    }
}
