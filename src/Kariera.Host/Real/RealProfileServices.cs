using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Gateway.Client;
using Kariera.Host.Services;
using Kariera.Profile.Directions;
using Kariera.Profile.Facts;
using Kariera.Profile.Import;
using Kariera.Profile.Interview;
using Kariera.Profile.Safety;
using ProfileFactStatus = Kariera.Profile.Facts.FactStatus;

namespace Kariera.Host.Real;

/// <summary>
/// The short interview (<see cref="InterviewEngine"/>: schema, scope guard, crisis protocol) and CV import (<see cref="CvImporter"/>, <see cref="FactExtractor"/>).
/// An answer that trips the crisis protocol is never stored; extracted facts stay proposed until the user approves them.
/// </summary>
internal sealed class RealProfileService(IKarieraStore store, InterviewEngine engine, CvImporter importer, FactExtractor extractor, FactApprovalService facts, IClock clock) : IProfileService
{
    public async Task<InterviewStateDto> GetInterviewAsync(CancellationToken ct = default) => State(await LoadAsync(ct), null);

    public async Task<InterviewStateDto> StartInterviewAsync(bool fromScratch, CancellationToken ct = default)
    {
        var session = engine.Start(Guid.NewGuid().ToString("N"), clock.UtcNow);
        // The first question of the schema (do you have a CV) is answered by the choice the user made on the start screen.
        var first = engine.Submit(session, InterviewEngine.HasCvQuestionId, [fromScratch ? "no" : "yes"], clock.UtcNow);
        var record = new InterviewRecord(true, first.Session);
        await store.SaveAsync(HostCollections.Settings, HostCollections.InterviewId, record, ct);
        return State(record, null);
    }

    public async Task<InterviewStateDto> AnswerAsync(InterviewAnswerRequest answer, CancellationToken ct = default)
    {
        var record = await LoadAsync(ct);
        if (!record.Started) throw ApiException.Invalid("interview_not_started");
        var step = engine.Next(record.Session);
        if (step is null) return State(record, null);
        if (step.Question.Id != answer.QuestionId) throw ApiException.Invalid("question_unexpected");

        var now = clock.UtcNow;
        var result = answer.Skip
            ? engine.Skip(record.Session, step.Question.Id, now)
            : engine.Submit(record.Session, step.Question.Id, Values(step, answer.Text), now);
        switch (result.Status)
        {
            case SubmitStatus.Crisis:
                return State(record, "crisis"); // nothing about the answer is kept
            case SubmitStatus.OutOfScope:
                throw ApiException.Invalid("answer_out_of_scope", result.Scope?.Message);
            case SubmitStatus.Invalid:
                throw ApiException.Invalid("answer_invalid", result.Error);
        }

        record = record with { Session = result.Session };
        await store.SaveAsync(HostCollections.Settings, HostCollections.InterviewId, record, ct);
        if (engine.IsComplete(record.Session) && engine.Next(record.Session) is null)
            await store.SaveAsync(HostCollections.Settings, HostCollections.CriteriaId, engine.BuildCriteria(record.Session), ct);
        return State(record, null);
    }

    public async Task<CvImportResult> ImportCvAsync(CvImportRequest request, CancellationToken ct = default)
    {
        ImportedDocument doc;
        if (!string.IsNullOrWhiteSpace(request.Text)) doc = importer.ImportPasted(request.Text);
        else if (!string.IsNullOrEmpty(request.ContentBase64))
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(request.ContentBase64); }
            catch (FormatException) { throw ApiException.Invalid(ErrorCodes.InputMissing); }
            doc = importer.ImportFile(request.Name, bytes);
        }
        else throw ApiException.Invalid(ErrorCodes.InputMissing);
        if (!doc.IsOk) throw ApiException.Invalid((doc.MessageKey ?? "import.failed").Replace('.', '_'));

        await RememberNameAsync(doc.Text, ct); // so the pseudonymiser masks the surname too, in this very call
        var source = new SourceDocument("src-" + Guid.NewGuid().ToString("N")[..12], request.Name.Trim(), doc.Text, clock.UtcNow);
        var extraction = await extractor.ExtractAsync(source, ct); // before anything is stored: a failed extraction leaves no half-imported CV
        if (extraction.ReplyUnparseable) throw new ApiException("extraction_failed", 502);
        await store.SaveAsync(HostCollections.Sources, source.Id, source, ct);
        await facts.ProposeAsync(extraction.Facts, ct);
        return new CvImportResult(source.Id, extraction.Facts.Count);
    }

    public async Task<IReadOnlyList<SourceDto>> ListSourcesAsync(CancellationToken ct = default) =>
        (await store.ListAsync<SourceDocument>(HostCollections.Sources, ct)).OrderBy(s => s.AddedAt)
            .Select(s => new SourceDto(s.Id, s.Name, s.AddedAt, s.Text.Length)).ToList();

    // The first line of a CV is usually the person's name. Used only to mask it before anything is sent and to head the CV; a wrong guess costs nothing (an extra word is masked).
    private async Task RememberNameAsync(string cvText, CancellationToken ct)
    {
        if (await store.GetAsync<ContactRecord>(HostCollections.Settings, HostCollections.ContactId, ct) is not null) return;
        var first = cvText.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        if (first is null) return;
        var words = first.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var looksLikeName = words.Length is >= 2 and <= 3 && words.All(w => w.Length <= 30 && char.IsUpper(w[0]) && w.All(c => char.IsLetter(c) || c == '-'));
        if (looksLikeName) await store.SaveAsync(HostCollections.Settings, HostCollections.ContactId, new ContactRecord(first, null, null, null), ct);
    }

    private async Task<InterviewRecord> LoadAsync(CancellationToken ct) =>
        await store.GetAsync<InterviewRecord>(HostCollections.Settings, HostCollections.InterviewId, ct)
        ?? new InterviewRecord(false, engine.Start("none", clock.UtcNow));

    // Choice and multi-choice answers arrive as option ids (comma separated); an option's label is accepted as well.
    private IReadOnlyList<string> Values(InterviewStep step, string? text)
    {
        var raw = text?.Trim() ?? "";
        if (step.Question.Kind is not (QuestionKind.Choice or QuestionKind.Multi)) return [raw];
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(v => step.Options.FirstOrDefault(o => string.Equals(o.Label, v, StringComparison.OrdinalIgnoreCase))?.Id ?? v).ToList();
    }

    private InterviewStateDto State(InterviewRecord r, string? notice)
    {
        if (!r.Started) return new InterviewStateDto(false, false, false, null, 0, 0, notice);
        var applicable = engine.Applicable(r.Session).ToList();
        var answered = applicable.Count(q => r.Session.Get(q.Id) is not null);
        var step = engine.Next(r.Session);
        InterviewQuestionDto? next = null;
        if (step is not null)
        {
            var q = step.Question;
            var options = q.Kind is QuestionKind.Choice or QuestionKind.Multi ? step.Options.Select(o => new InterviewOptionDto(o.Id, o.Label, o.Exclusive)).ToList() : null;
            next = new InterviewQuestionDto(q.Id, step.ModuleTitle, q.Text, q.Help, answered + 1, applicable.Count, Kind(q.Kind), options);
        }
        return new InterviewStateDto(true, r.Session.FromScratch, step is null, next, answered, applicable.Count, notice);
    }

    private static string Kind(QuestionKind k) => k switch
    {
        QuestionKind.Choice => "choice", QuestionKind.Multi => "multi", QuestionKind.Number => "number", QuestionKind.TextList => "list", _ => "text",
    };
}

/// <summary>Facts with their quotes and the approve / edit / reject flow of <see cref="FactApprovalService"/>.</summary>
internal sealed class RealFactsService(FactApprovalService approval, IKarieraStore store) : IFactsService
{
    public async Task<IReadOnlyList<FactDto>> ListAsync(Services.FactStatus? status, CancellationToken ct = default)
    {
        var sources = await SourcesAsync(ct);
        return (await approval.ListAsync(null, ct)).Select(r => ToDto(r, sources)).Where(f => status is null || f.Status == status)
            .OrderBy(f => f.SourceId, StringComparer.Ordinal).ThenBy(f => f.Id, StringComparer.Ordinal).ToList();
    }

    public Task<FactDto> ApproveAsync(string id, CancellationToken ct = default) => ChangeAsync(id, () => approval.ApproveAsync(id, ct), ct);

    public Task<FactDto> EditAsync(string id, string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) throw ApiException.Invalid(ErrorCodes.InputMissing);
        return ChangeAsync(id, () => approval.EditAsync(id, text, ct), ct);
    }

    public Task<FactDto> RejectAsync(string id, CancellationToken ct = default) => ChangeAsync(id, () => approval.RejectAsync(id, ct), ct);

    private async Task<FactDto> ChangeAsync(string id, Func<Task<bool>> change, CancellationToken ct)
    {
        if (!await change()) throw ApiException.NotFound(id);
        var record = (await approval.ListAsync(null, ct)).First(r => r.Fact.Id == id);
        return ToDto(record, await SourcesAsync(ct));
    }

    private async Task<Dictionary<string, string>> SourcesAsync(CancellationToken ct) =>
        (await store.ListAsync<SourceDocument>(HostCollections.Sources, ct)).ToDictionary(s => s.Id, s => s.Name, StringComparer.Ordinal);

    private static FactDto ToDto(FactRecord r, Dictionary<string, string> sources) => new(r.Fact.Id, r.Fact.Kind, r.Fact.Text, r.Fact.Quote, r.Fact.SourceId,
        sources.GetValueOrDefault(r.Fact.SourceId, ""), r.Status switch
        {
            ProfileFactStatus.Proposed => Services.FactStatus.Proposed,
            ProfileFactStatus.Rejected => Services.FactStatus.Rejected,
            _ => Services.FactStatus.Approved,
        }, r.Fact.From, r.Fact.To);
}

/// <summary>Career directions: code maps approved facts onto the occupation pack; a refresh adds the model's wording (never numbers that code did not produce).</summary>
internal sealed class RealDirectionsService(IKarieraStore store, DirectionService directions, IOccupationCatalog catalog, HostData data) : IDirectionsService
{
    private const string Collection = "host.directions", ChosenId = "chosen";
    private sealed record Stored(IReadOnlyList<DirectionDto> Directions);
    private sealed record Chosen(string Id);

    public async Task<IReadOnlyList<DirectionDto>> ListAsync(CancellationToken ct = default)
    {
        var stored = await store.GetAsync<Stored>(Collection, "latest", ct);
        if (stored is not null) return await MarkAsync(stored.Directions, ct);
        // Nothing refreshed yet: the code-only proposal is free and deterministic, so the screen is never empty for a person with approved facts.
        var plain = new DirectionService(catalog);
        return await MarkAsync(await BuildAsync(plain, ct), ct);
    }

    public async Task<DirectionDto> ChooseAsync(string id, CancellationToken ct = default)
    {
        var all = await ListAsync(ct);
        if (all.All(d => d.Id != id)) throw ApiException.NotFound(id);
        await store.SaveAsync(HostCollections.Settings, ChosenId, new Chosen(id), ct);
        return (await MarkAsync(all, ct)).First(d => d.Id == id);
    }

    public async Task<IReadOnlyList<DirectionDto>> RefreshAsync(CancellationToken ct = default)
    {
        var built = await BuildAsync(directions, ct);
        await store.SaveAsync(Collection, "latest", new Stored(built), ct);
        return await MarkAsync(built, ct);
    }

    private async Task<IReadOnlyList<DirectionDto>> BuildAsync(DirectionService service, CancellationToken ct)
    {
        var facts = await data.ApprovedFactsAsync(ct);
        if (facts.Count == 0) return [];
        var quotes = facts.ToDictionary(f => f.Id, f => f.Quote, StringComparer.Ordinal);
        var proposal = await service.ProposeAsync(facts, ct);
        return proposal.Directions.Select(d =>
        {
            var support = d.Support.FirstOrDefault();
            return new DirectionDto(d.Direction.Id, d.Direction.Title, d.Direction.Fit,
                d.Direction.Evidence.Where(quotes.ContainsKey).Select(id => new EvidenceDto(id, quotes[id])).ToList(),
                d.Direction.Gaps, d.Direction.DemandNote, d.Direction.DemandSource,
                d.Training.Select(t => new TrainingDto(t.Name, null, t.Source)).ToList(),
                support is null ? null : $"{support.Name}: {support.Description}", support?.Source, false,
                d.ExplanationOrigin == TextOrigin.Model ? d.Explanation : null);
        }).ToList();
    }

    private async Task<IReadOnlyList<DirectionDto>> MarkAsync(IReadOnlyList<DirectionDto> list, CancellationToken ct)
    {
        var chosen = (await store.GetAsync<Chosen>(HostCollections.Settings, ChosenId, ct))?.Id;
        return list.Select(d => d with { Chosen = d.Id == chosen }).ToList();
    }
}
