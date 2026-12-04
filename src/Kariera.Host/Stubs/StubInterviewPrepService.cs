using Kariera.Core.Domain;
using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: one question per requirement of the offer. The suggested answer is the approved fact (with its quote) that the offer evaluation points to; with no approved fact there is no answer and the requirement counts as uncovered. Coverage is counted by code.</summary>
internal sealed class StubInterviewPrepService(StubOffersService offers, StubFactsService facts) : IInterviewPrepService, IStubResettable
{
    private readonly object _gate = new();
    private readonly Dictionary<(string Offer, string Question), string> _answers = [];

    public async Task<InterviewPrepDto> GetAsync(string offerId, CancellationToken ct = default)
    {
        var offer = await offers.GetAsync(offerId, ct);
        var approved = facts.Approved().ToDictionary(f => f.Id);
        var questions = new List<PrepQuestionDto>();
        var uncovered = new List<string>();
        lock (_gate)
        {
            for (var i = 0; i < offer.Requirements.Count; i++)
            {
                var r = offer.Requirements[i];
                var fact = r.State == MatchState.Met && r.FactId is not null && approved.TryGetValue(r.FactId, out var f) ? f : null;
                if (fact is null) uncovered.Add(r.Requirement);
                var qid = $"q-{i + 1}";
                questions.Add(new PrepQuestionDto(qid, HostText.Format("prep.question", ("requirement", r.Requirement)), r.Requirement, fact?.Text, fact?.Id, fact?.Quote,
                    _answers.TryGetValue((offerId, qid), out var a) ? a : null));
            }
        }
        return new InterviewPrepDto(offerId, offer.Summary.Title, questions, new CoverageDto(offer.Requirements.Count, offer.Requirements.Count - uncovered.Count, uncovered));
    }

    public async Task<InterviewPrepDto> SaveAnswerAsync(string offerId, string questionId, string answer, CancellationToken ct = default)
    {
        var prep = await GetAsync(offerId, ct);
        if (prep.Questions.All(q => q.Id != questionId)) throw ApiException.NotFound(questionId);
        lock (_gate) _answers[(offerId, questionId)] = answer;
        return await GetAsync(offerId, ct);
    }

    public void Reset() { lock (_gate) _answers.Clear(); }
}
