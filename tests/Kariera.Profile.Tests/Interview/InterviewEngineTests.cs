using System.Text.Json;
using Kariera.Contracts;
using Kariera.Core.Testing;
using Kariera.Profile.Interview;
using Kariera.Profile.Safety;
using Kariera.Profile.Tests.Safety;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Interview;

public class InterviewEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 10, 0, 0, TimeSpan.Zero);
    private readonly InterviewEngine _engine = new(InterviewSchemaLoader.LoadEmbedded());

    private InterviewSession Answer(InterviewSession s, string id, params string[] values)
    {
        var r = _engine.Submit(s, id, values, Now);
        r.Status.ShouldBe(SubmitStatus.Accepted, $"{id}: {r.Error}");
        return r.Session;
    }

    private InterviewSession CvLessSession()
    {
        var s = _engine.Start("s1", Now);
        s = Answer(s, "goal.has_cv", "no");
        s = Answer(s, "goal.occupations", "warehouse worker, driver");
        s = Answer(s, "goal.region", "slaskie");
        s = Answer(s, "experience.casual", "warehouse", "retail");
        s = Answer(s, "experience.caregiving", "elderly");
        s = Answer(s, "experience.volunteering", "none");
        s = Answer(s, "skills.licences", "b", "forklift");
        s = Answer(s, "skills.languages", "none");
        s = Answer(s, "skills.tools", "cash");
        s = Answer(s, "constraints.limits", "no-nights", "no-car");
        s = Answer(s, "constraints.remote", "no");
        s = Answer(s, "constraints.contracts", "employment", "mandate");
        s = Answer(s, "expectations.threshold", "balanced");
        return s;
    }

    [Fact]
    public void First_question_is_the_cv_question_and_nothing_else_is_asked_before_it()
    {
        var s = _engine.Start("s", Now);
        _engine.Next(s)!.Question.Id.ShouldBe("goal.has_cv");
        _engine.IsComplete(s).ShouldBeFalse();
    }

    [Fact]
    public void Cv_less_user_is_asked_scratch_questions_and_cv_user_is_not()
    {
        var scratch = Answer(_engine.Start("a", Now), "goal.has_cv", "no");
        _engine.Applicable(scratch).Select(q => q.Id).ShouldContain("experience.casual");
        var withCv = Answer(_engine.Start("b", Now), "goal.has_cv", "yes");
        _engine.Applicable(withCv).Select(q => q.Id).ShouldNotContain("experience.casual");
        _engine.Applicable(withCv).Select(q => q.Id).ShouldContain("goal.occupations");
    }

    [Fact]
    public void Flow_for_a_cv_less_user_ends_with_complete_criteria()
    {
        var s = _engine.Start("s1", Now);
        var guard = 0;
        while (_engine.Next(s) is { } step && step.Question.Required && guard++ < 50)
        {
            var q = step.Question;
            s = q.Id switch
            {
                "goal.has_cv" => Answer(s, q.Id, "no"),
                "goal.occupations" => Answer(s, q.Id, "warehouse worker, driver"),
                _ => Answer(s, q.Id, step.Options.Count > 0 ? [step.Options[^1].Id] : ["x"]),
            };
        }
        _engine.IsComplete(s).ShouldBeTrue();
        var c = _engine.BuildCriteria(s);
        c.Keywords.ShouldNotBeEmpty();
        c.Threshold.ShouldBeInRange(1, 100);
    }

    [Fact]
    public void Scratch_session_builds_criteria_from_answers()
    {
        var s = CvLessSession();
        _engine.IsComplete(s).ShouldBeTrue();
        s = Answer(s, "goal.city", "Katowice");
        s = Answer(s, "constraints.exclusions", "telemarketing; piecework");
        s = Answer(s, "expectations.min_pay", "4 500,50");
        var c = _engine.BuildCriteria(s);
        c.Keywords.Take(2).ShouldBe(["warehouse worker", "driver"]);
        c.Keywords.Count.ShouldBeGreaterThan(2);
        c.ExcludeKeywords.ShouldContain("telemarketing");
        c.ExcludeKeywords.ShouldContain("piecework");
        c.ExcludeKeywords.Count.ShouldBeGreaterThan(2);
        c.Region.ShouldBe(_engine.Schema.Lists["regions"].First(o => o.Id == "slaskie").Label);
        c.City.ShouldBe("Katowice");
        c.RemoteOk.ShouldBeFalse();
        c.ContractTypes.ShouldBe(["employment", "mandate"]);
        c.MinMonthlyGross.ShouldBe(4500.50m);
        c.Threshold.ShouldBe(60);
    }

    [Fact]
    public void Whole_country_means_no_region_and_any_contract_means_empty_list()
    {
        var s = CvLessSession();
        s = Answer(s, "goal.region", "all");
        s = Answer(s, "constraints.contracts", "any");
        s = Answer(s, "constraints.remote", "ok");
        s = Answer(s, "expectations.threshold", "strict");
        var c = _engine.BuildCriteria(s);
        c.Region.ShouldBeNull();
        c.ContractTypes.ShouldBeEmpty();
        c.RemoteOk.ShouldBeTrue();
        c.Threshold.ShouldBe(75);
    }

    [Fact]
    public void Criteria_cannot_be_built_from_an_incomplete_session()
    {
        Should.Throw<InvalidOperationException>(() => _engine.BuildCriteria(_engine.Start("s", Now)));
    }

    [Fact]
    public void Next_asks_required_first_then_optional_then_finishes()
    {
        var s = CvLessSession();
        var next = _engine.Next(s)!;
        next.Question.Required.ShouldBeFalse();
        next.AnsweredRequired.ShouldBe(next.TotalRequired);
        foreach (var q in _engine.Applicable(s).Where(q => !q.Required)) s = _engine.Skip(s, q.Id, Now).Session;
        _engine.Next(s).ShouldBeNull();
    }

    [Fact]
    public void Required_questions_cannot_be_skipped_and_missing_answers_are_invalid()
    {
        var s = _engine.Start("s", Now);
        _engine.Skip(s, "goal.has_cv", Now).Status.ShouldBe(SubmitStatus.Invalid);
        _engine.Submit(s, "goal.has_cv", [], Now).Error.ShouldBe("required");
    }

    [Theory]
    [InlineData("goal.has_cv", "maybe", "bad_option")]
    [InlineData("goal.region", "atlantis", "bad_option")]
    [InlineData("expectations.min_pay", "abc", "not_a_number")]
    [InlineData("expectations.min_pay", "-5", "out_of_range")]
    [InlineData("nope.nope", "x", "unknown_question")]
    public void Invalid_answers_are_rejected_with_a_code(string id, string value, string error)
    {
        var s = _engine.Start("s", Now);
        var r = _engine.Submit(s, id, value.Split(','), Now);
        r.Status.ShouldBe(SubmitStatus.Invalid);
        r.Error.ShouldBe(error);
        r.Session.ShouldBe(s);
    }

    [Fact]
    public void Exclusive_option_cannot_be_mixed_and_text_limits_apply()
    {
        var s = _engine.Start("s", Now);
        _engine.Submit(s, "skills.licences", ["none", "b"], Now).Error.ShouldBe("exclusive_option");
        _engine.Submit(s, "goal.occupations", ["a, b, c, d, e, f"], Now).Error.ShouldBe("too_many");
        _engine.Submit(s, "goal.city", [new string('x', 200)], Now).Error.ShouldBe("too_long");
    }

    [Fact]
    public void Answering_again_replaces_the_previous_answer()
    {
        var s = Answer(_engine.Start("s", Now), "goal.has_cv", "no");
        s = Answer(s, "goal.has_cv", "yes");
        s.Answers.Count(a => a.QuestionId == "goal.has_cv").ShouldBe(1);
        s.FromScratch.ShouldBeFalse();
    }

    [Fact]
    public void Session_round_trips_through_json()
    {
        var s = CvLessSession();
        var json = JsonSerializer.Serialize(s, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var back = JsonSerializer.Deserialize<InterviewSession>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        back.Id.ShouldBe(s.Id);
        back.Answers.Select(a => (a.QuestionId, string.Join('|', a.Values))).ShouldBe(s.Answers.Select(a => (a.QuestionId, string.Join('|', a.Values))));
        _engine.BuildCriteria(back).Keywords.ShouldBe(_engine.BuildCriteria(s).Keywords);
    }

    [Fact]
    public async Task Crisis_text_is_never_stored_not_in_session_result_store_or_gateway()
    {
        var gateway = new FakeGateway(_ => "Simpler question?");
        var engine = new InterviewEngine(InterviewSchemaLoader.LoadEmbedded(), gateway: gateway);
        var store = new InMemoryStore();
        var s = engine.Start("s", Now);
        s = engine.Submit(s, "goal.has_cv", ["no"], Now).Session;
        var before = JsonSerializer.Serialize(s);

        foreach (var c in SafetyFixtures.Crisis())
        {
            var r = engine.Submit(s, "goal.occupations", [c.Text], Now);
            r.Status.ShouldBe(SubmitStatus.Crisis);
            r.Card.ShouldNotBeNull();
            r.Card!.Category.ToString().ShouldBe(c.Category);
            r.Session.ShouldBeSameAs(s);
            await store.SaveAsync("interviews", r.Session.Id, r.Session);
            var dump = JsonSerializer.Serialize(r).ToLowerInvariant();
            dump.ShouldNotContain(c.Text.ToLowerInvariant().TrimEnd('.'));
        }
        JsonSerializer.Serialize(s).ShouldBe(before);
        (await store.GetAsync<InterviewSession>("interviews", "s"))!.Answers.ShouldAllBe(a => a.QuestionId == "goal.has_cv");

        await engine.RephraseAsync(engine.Next(s)!);
        gateway.Requests.SelectMany(r => r.Messages).Select(m => m.Content).ShouldAllBe(t => SafetyFixtures.Crisis().All(c => !t.Contains(c.Text)));
    }

    [Fact]
    public void Crisis_check_runs_before_validation_even_on_too_long_text()
    {
        var s = _engine.Start("s", Now);
        var text = SafetyFixtures.Crisis()[0].Text + " " + new string('a', 300);
        _engine.Submit(s, "goal.city", [text], Now).Status.ShouldBe(SubmitStatus.Crisis);
    }

    [Fact]
    public void Out_of_scope_free_text_is_refused_and_not_stored()
    {
        var s = Answer(_engine.Start("s", Now), "goal.has_cv", "no");
        var legal = SafetyFixtures.Scope().First(c => c.Expected == "LegalAdvice").Text;
        var r = _engine.Submit(s, "goal.city", [legal], Now);
        r.Status.ShouldBe(SubmitStatus.OutOfScope);
        r.Scope!.Message.ShouldNotBeNullOrWhiteSpace();
        r.Session.ShouldBeSameAs(s);
    }

    [Fact]
    public void Ordinary_template_sentences_are_accepted_as_free_text()
    {
        var s = _engine.Start("s", Now);
        foreach (var sentence in SafetyFixtures.Ordinary().Where(x => x.Length <= 80))
            _engine.Submit(s, "goal.city", [sentence], Now).Status.ShouldBe(SubmitStatus.Accepted, sentence);
    }

    [Fact]
    public async Task Rephrase_without_gateway_returns_the_schema_text()
    {
        var step = _engine.Next(_engine.Start("s", Now))!;
        (await _engine.RephraseAsync(step)).ShouldBe(step.Question.Text);
    }

    [Fact]
    public async Task Rephrase_uses_interview_turn_and_sends_only_the_question()
    {
        var gateway = new FakeGateway(_ => "  Plain question?  ");
        var engine = new InterviewEngine(InterviewSchemaLoader.LoadEmbedded(), gateway: gateway);
        var s = engine.Start("s", Now);
        s = engine.Submit(s, "goal.has_cv", ["no"], Now).Session;
        s = engine.Submit(s, "goal.occupations", ["driver"], Now).Session;
        var step = engine.Next(s)!;
        (await engine.RephraseAsync(step)).ShouldBe("Plain question?");
        var req = gateway.Requests.Single();
        req.StepId.ShouldBe(StepIds.InterviewTurn);
        StepCatalog.Find(req.StepId).ShouldNotBeNull();
        req.Messages.Single().Content.ShouldBe(step.Question.Text);
        req.Messages.Single().Content.ShouldNotContain("driver");
    }

    [Theory]
    [InlineData("")]
    [InlineData("see http://evil.example now")]
    public async Task Odd_rephrase_output_falls_back_to_the_schema_text(string output)
    {
        var engine = new InterviewEngine(InterviewSchemaLoader.LoadEmbedded(), gateway: new FakeGateway(_ => output));
        var step = engine.Next(engine.Start("s", Now))!;
        (await engine.RephraseAsync(step)).ShouldBe(step.Question.Text);
        var long_ = new InterviewEngine(InterviewSchemaLoader.LoadEmbedded(), gateway: new FakeGateway(_ => new string('a', 500)));
        (await long_.RephraseAsync(step)).ShouldBe(step.Question.Text);
    }

    [Fact]
    public async Task Gateway_failure_falls_back_to_the_schema_text()
    {
        var engine = new InterviewEngine(InterviewSchemaLoader.LoadEmbedded(), gateway: new FakeGateway(_ => throw new InvalidOperationException("boom")));
        var step = engine.Next(engine.Start("s", Now))!;
        (await engine.RephraseAsync(step)).ShouldBe(step.Question.Text);
    }

    [Fact]
    public void Next_question_does_not_depend_on_the_gateway()
    {
        var gateway = new FakeGateway(_ => "Which question now? goal.city");
        var engine = new InterviewEngine(InterviewSchemaLoader.LoadEmbedded(), gateway: gateway);
        var s = engine.Submit(engine.Start("s", Now), "goal.has_cv", ["yes"], Now).Session;
        engine.Next(s)!.Question.Id.ShouldBe("goal.occupations");
        gateway.Requests.ShouldBeEmpty();
    }
}
