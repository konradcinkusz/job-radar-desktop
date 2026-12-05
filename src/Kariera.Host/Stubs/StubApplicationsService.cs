using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: four demo applications with dates relative to today. A reminder is due when its date has come and the application is still open (planned, sent, interview) — decided by code.</summary>
internal sealed class StubApplicationsService(DemoData demo, StubOffersService offers, IClock clock) : IApplicationsService, IStubResettable
{
    private sealed record Row(string Id, string OfferId, DateOnly AppliedOn, ApplicationStatus Status, string? Note, DateOnly? RemindOn);

    private readonly object _gate = new();
    private List<Row> _rows = Seed(demo, clock);
    private int _seq = demo.Applications.Count;

    public Task<IReadOnlyList<ApplicationDto>> ListAsync(CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<ApplicationDto>>(_rows.Select(Map).OrderByDescending(a => a.AppliedOn).ToList());
    }

    public Task<IReadOnlyList<ApplicationDto>> ListDueRemindersAsync(CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<ApplicationDto>>(_rows.Select(Map).Where(a => a.ReminderDue).OrderBy(a => a.RemindOn).ToList());
    }

    public Task<ApplicationDto> AddAsync(AddApplicationRequest request, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (offers.Peek(request.OfferId) is null) throw ApiException.NotFound(request.OfferId);
            var row = new Row($"A-{++_seq}", request.OfferId, Today(), request.Status, request.Note, request.RemindOn);
            _rows.Add(row);
            return Task.FromResult(Map(row));
        }
    }

    public Task<ApplicationDto> UpdateAsync(string id, UpdateApplicationRequest request, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var i = _rows.FindIndex(r => r.Id == id);
            if (i < 0) throw ApiException.NotFound(id);
            var r = _rows[i];
            _rows[i] = r with
            {
                Status = request.Status ?? r.Status,
                Note = request.Note ?? r.Note,
                RemindOn = request.ClearReminder ? null : request.RemindOn ?? r.RemindOn,
            };
            return Task.FromResult(Map(_rows[i]));
        }
    }

    public Task DeleteAsync(string id, CancellationToken ct = default)
    {
        lock (_gate) { if (_rows.RemoveAll(r => r.Id == id) == 0) throw ApiException.NotFound(id); }
        return Task.CompletedTask;
    }

    public void Reset() { lock (_gate) { _rows = Seed(demo, clock); _seq = demo.Applications.Count; } }

    private DateOnly Today() => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

    private ApplicationDto Map(Row r)
    {
        var offer = offers.Peek(r.OfferId);
        var open = r.Status is ApplicationStatus.Planned or ApplicationStatus.Sent or ApplicationStatus.Interview;
        return new ApplicationDto(r.Id, r.OfferId, offer?.Title ?? r.OfferId, offer?.Company, r.AppliedOn, r.Status, r.Note, r.RemindOn, open && r.RemindOn is { } d && d <= Today());
    }

    private static List<Row> Seed(DemoData demo, IClock clock)
    {
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        return demo.Applications.Select(a => new Row(a.Id, a.OfferId, today.AddDays(-a.DaysAgo), a.Status, a.Note, a.RemindInDays is { } d ? today.AddDays(d) : null)).ToList();
    }
}
