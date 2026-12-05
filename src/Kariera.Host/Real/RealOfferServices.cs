using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Gateway.Client;
using Kariera.Host.Services;
using Kariera.Offers.Identity;
using Kariera.Offers.Import;
using Kariera.Offers.Ranking;
using Kariera.Offers.Safety;
using Kariera.Offers.Scoring;
using Kariera.Offers.Search;

namespace Kariera.Host.Real;

/// <summary>What the host keeps of one evaluation: the numbers and the evidence, in the shape the UI shows. The model only extracted requirements; matching against facts was done by code.</summary>
internal sealed record StoredAssessment(string OfferId, int Score, double Confidence, string Why, IReadOnlyList<RequirementDto> Requirements,
    IReadOnlyList<OfferWarningDto> Warnings, IReadOnlyList<RequirementMatch> Matches, IReadOnlyList<SuspicionFinding> Suspicions,
    IReadOnlyList<InjectionHit> InjectionHits, bool HiddenCharacters, DateTimeOffset At);

/// <summary>Scores offers (<see cref="OfferScorer"/>), keeps the results and answers the list screens. Shared by the offers and the search service.</summary>
internal sealed class OfferEvaluations(IKarieraStore store, OfferScorer scorer, HostData data, IClock clock)
{
    public async Task<StoredAssessment?> GetAsync(string offerId, CancellationToken ct) =>
        await store.GetAsync<StoredAssessment>(HostCollections.Assessments, offerId, ct);

    public async Task<StoredAssessment> EvaluateAsync(Offer offer, CancellationToken ct)
    {
        var facts = await data.ApprovedFactsAsync(ct);
        var a = await scorer.EvaluateAsync(offer, facts, ct);
        var warnings = new List<OfferWarningDto>();
        if (a.Injection.IsFlagged)
            warnings.Add(new OfferWarningDto("injection_attempt", a.Injection.Hits.FirstOrDefault()?.Excerpt ?? "", null));
        warnings.AddRange(a.Suspicions.Select(s => new OfferWarningDto(Snake(s.Rule), s.Reason + " " + s.Evidence, s.Reference)));
        if (string.IsNullOrWhiteSpace(offer.Company)) warnings.Add(new OfferWarningDto("no_company", "", null));
        if (string.IsNullOrWhiteSpace(offer.Salary)) warnings.Add(new OfferWarningDto("no_salary", "", null));

        var stored = new StoredAssessment(offer.Id, a.Evaluation.Score, a.Evaluation.Confidence, a.Explanation,
            a.Details.Select(d => new RequirementDto(d.Match.Requirement, d.Match.State, d.Match.FactId, d.Match.Quote, d.Gap)).ToList(),
            warnings, a.Evaluation.Requirements, a.Suspicions, a.Injection.Hits, a.Injection.HadHiddenCharacters, clock.UtcNow);
        await store.SaveAsync(HostCollections.Assessments, offer.Id, stored, ct);
        return stored;
    }

    /// <summary>Scores at most <paramref name="max"/> offers right away, so one search cannot spend the balance; stops quietly when the AI service is unavailable (no credits, no consent, offline).</summary>
    public async Task ScoreNewAsync(IEnumerable<Offer> fresh, int max, CancellationToken ct)
    {
        foreach (var o in fresh.Take(max))
        {
            try { await EvaluateAsync(o, ct); }
            catch (GatewayException) { return; } // the offers stay in the list, unscored
        }
    }

    public OfferSummaryDto Summary(Offer o, StoredAssessment? a) =>
        new(o.Id, o.Title, o.Company, o.Location, o.Salary, o.Source, o.Origin, a?.Score ?? 0, o.Status, a?.Warnings.Count ?? 0, o.FirstSeen);

    public OfferDetailDto Detail(Offer o, StoredAssessment? a) =>
        new(Summary(o, a), o.Url, o.Description, a?.Requirements ?? [], a?.Warnings ?? [], a?.Confidence ?? 0, a?.Why);

    private static string Snake(SuspicionRule rule) =>
        string.Concat(rule.ToString().Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}

/// <summary>Offers: paste import, scoring, the "today" ranking and dismissal.</summary>
internal sealed class RealOffersService(OfferRepository repository, OfferImporter importer, OfferEvaluations evaluations, TodayRanker ranker, HostData data, IKarieraStore store) : IOffersService
{
    public async Task<IReadOnlyList<OfferSummaryDto>> ListAsync(OfferView view, CancellationToken ct = default)
    {
        var all = await repository.ListAsync(ct);
        var assessments = (await store.ListAsync<StoredAssessment>(HostCollections.Assessments, ct)).ToDictionary(a => a.OfferId, StringComparer.Ordinal);
        StoredAssessment? A(Offer o) => assessments.GetValueOrDefault(o.Id);
        switch (view)
        {
            case OfferView.Dismissed:
                return all.Where(o => o.Status == OfferStatus.Dismissed).OrderByDescending(o => o.FirstSeen).Select(o => evaluations.Summary(o, A(o))).ToList();
            case OfferView.Today:
                var candidates = all.Where(o => A(o) is not null).Select(o => new RankCandidate(o, ToAssessment(o, A(o)!)));
                var ranking = ranker.Rank(candidates, await data.CriteriaAsync(ct));
                return ranking.Ranked.Select(r => evaluations.Summary(r.Offer, A(r.Offer))).ToList();
            default:
                return all.Where(o => o.Status != OfferStatus.Dismissed).OrderByDescending(o => o.FirstSeen).Select(o => evaluations.Summary(o, A(o))).ToList();
        }
    }

    public async Task<OfferDetailDto> GetAsync(string id, CancellationToken ct = default)
    {
        var offer = await repository.GetAsync(id, ct) ?? throw ApiException.NotFound(id);
        return evaluations.Detail(offer, await evaluations.GetAsync(id, ct));
    }

    public async Task<OfferDetailDto> ImportAsync(ImportOfferRequest request, CancellationToken ct = default)
    {
        var parsed = string.IsNullOrWhiteSpace(request.Url) ? importer.FromPastedText(request.Text) : importer.FromLinkText(request.Url, request.Text);
        var upsert = await repository.UpsertAsync(parsed, ct);
        var existing = upsert.IsNew ? null : await evaluations.GetAsync(upsert.Offer.Id, ct);
        try
        {
            var assessment = existing ?? await evaluations.EvaluateAsync(upsert.Offer, ct); // a pasted offer that is already known is not charged twice
            return evaluations.Detail(upsert.Offer, assessment);
        }
        catch when (upsert.IsNew)
        {
            // The request fails as a whole (no credits, no network, ...): the offer is not left behind half done, the user can paste it again.
            await store.DeleteAsync(OfferRepository.Collection, upsert.Offer.Id, CancellationToken.None);
            throw;
        }
    }

    public async Task<OfferSummaryDto> DismissAsync(string id, CancellationToken ct = default)
    {
        var offer = await repository.GetAsync(id, ct) ?? throw ApiException.NotFound(id);
        var updated = offer with { Status = OfferStatus.Dismissed };
        await store.SaveAsync(OfferRepository.Collection, id, updated, ct);
        return evaluations.Summary(updated, await evaluations.GetAsync(id, ct));
    }

    // The ranker reads the scorer's assessment; everything it uses was stored with the evaluation.
    private static OfferAssessment ToAssessment(Offer offer, StoredAssessment a) => new(
        new OfferEvaluation(offer.Id, a.Score, a.Matches, a.Warnings.Select(w => w.Code).ToList(), a.Confidence),
        [], a.Suspicions, new InjectionScan("", a.InjectionHits, a.HiddenCharacters), 0, a.Why);
}
