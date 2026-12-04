using Kariera.Core.Abstractions;
using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub interview and CV import. The interview asks the five demo questions; an answer containing the marker <see cref="CrisisMarker"/> triggers the safety notice like the real scope guard would.
/// The import does not read the text: it records the source and the demo facts (always the same) stay proposed until the user approves them.</summary>
internal sealed class StubProfileService(DemoData demo, IClock clock, StubLedger ledger) : IProfileService, IStubResettable
{
    public const string CrisisMarker = "CRISIS-DEMO";
    private readonly object _gate = new();
    private bool _started, _fromScratch;
    private int _answered;
    private string? _safety;
    private readonly List<SourceDto> _sources = [];

    public Task<InterviewStateDto> GetInterviewAsync(CancellationToken ct = default) { lock (_gate) return Task.FromResult(State()); }

    public Task<InterviewStateDto> StartInterviewAsync(bool fromScratch, CancellationToken ct = default)
    {
        lock (_gate) { _started = true; _fromScratch = fromScratch; _answered = 0; _safety = null; return Task.FromResult(State()); }
    }

    public Task<InterviewStateDto> AnswerAsync(InterviewAnswerRequest answer, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_started) throw ApiException.Invalid("interview_not_started");
            if (_answered >= demo.Interview.Count) return Task.FromResult(State());
            if (demo.Interview[_answered].Id != answer.QuestionId) throw ApiException.Invalid("question_unexpected");
            if (!answer.Skip && answer.Text?.Contains(CrisisMarker, StringComparison.Ordinal) == true)
            {
                _safety = "crisis"; // nothing about the answer is kept
                return Task.FromResult(State());
            }
            _safety = null;
            if (!answer.Skip) ledger.Charge(StubCost.Interview);
            _answered++;
            return Task.FromResult(State());
        }
    }

    public Task<CvImportResult> ImportCvAsync(CvImportRequest request, CancellationToken ct = default)
    {
        ledger.Charge(StubCost.CvImport);
        lock (_gate)
        {
            var chars = request.Text?.Length ?? request.ContentBase64!.Length;
            var id = $"src-{_sources.Count + 1}";
            _sources.Add(new SourceDto(id, request.Name.Trim(), clock.UtcNow, chars));
            return Task.FromResult(new CvImportResult(id, demo.Facts.Count));
        }
    }

    public Task<IReadOnlyList<SourceDto>> ListSourcesAsync(CancellationToken ct = default) { lock (_gate) return Task.FromResult<IReadOnlyList<SourceDto>>(_sources.ToList()); }

    public void Reset() { lock (_gate) { _started = _fromScratch = false; _answered = 0; _safety = null; _sources.Clear(); } }

    private InterviewStateDto State()
    {
        var total = demo.Interview.Count;
        var completed = _started && _answered >= total;
        InterviewQuestionDto? next = null;
        if (_started && !completed)
        {
            var q = demo.Interview[_answered];
            next = new InterviewQuestionDto(q.Id, q.Module, q.Text, q.Hint, _answered + 1, total);
        }
        return new InterviewStateDto(_started, _fromScratch, completed, next, _answered, total, _safety);
    }
}
