using Kariera.Contracts;
using Kariera.Core.Domain;
using Kariera.Core.Testing;
using Shouldly;
using Xunit;

namespace Kariera.Tracking.Tests;

public class InterviewPrepTests
{
    // Synthetic approved facts. The quote is the verbatim source sentence.
    private static readonly Fact Python = new("f-python", FactKind.Skill, Synthetic.Text("fact.python"),
        Synthetic.Text("fact.python"), "src-1", Approved: true);

    private static readonly Fact ThreeYears = new("f-years", FactKind.Experience, Synthetic.Text("fact.years"),
        Synthetic.Text("fact.years"), "src-1", Approved: true);

    private static readonly Fact Draft = new("f-draft", FactKind.Certification, Synthetic.Text("fact.draft"),
        Synthetic.Text("fact.draft"), "src-2", Approved: false);

    private static readonly string[] Requirements = [Synthetic.Text("req.pythonShort"), Synthetic.Text("req.reporting")];

    private static FakeGateway Gateway(string questionsReply, string answersReply) =>
        new(request => request.System.Contains("prepare job interview questions", StringComparison.Ordinal) ? questionsReply : answersReply);

    private static Task<AnswerDraftResult> Draft1(FakeGateway gateway, PrepQuestion question, params Fact[] facts) =>
        new InterviewPrepService(gateway).DraftAnswersAsync([question], facts);

    [Fact]
    public async Task Questions_are_mapped_to_their_requirement_and_sent_as_the_interview_prep_step()
    {
        var gateway = Gateway(Synthetic.Reply("reply.questions.two"), "{}");

        var questions = await new InterviewPrepService(gateway).GenerateQuestionsAsync(Synthetic.Text("offer.title"), Requirements);

        questions.Select(q => (q.RequirementIndex, q.Requirement, q.Question)).ShouldBe(
        [
            (0, Requirements[0], Synthetic.Text("q.python")),
            (1, Requirements[1], Synthetic.Text("q.reporting")),
        ]);
        gateway.Requests.Count.ShouldBe(1);
        gateway.Requests[0].StepId.ShouldBe(StepIds.InterviewPrep);
    }

    [Fact]
    public async Task Invented_indexes_blank_questions_and_duplicates_are_ignored()
    {
        var gateway = Gateway(Synthetic.Reply("reply.questions.messy"), "{}");

        var questions = await new InterviewPrepService(gateway).GenerateQuestionsAsync(Synthetic.Text("offer.title"), Requirements);

        questions.Select(q => q.Question).ShouldBe([Synthetic.Text("q.first")]);
    }

    [Fact]
    public async Task No_requirements_means_no_call_to_the_model()
    {
        var gateway = Gateway("{}", "{}");

        (await new InterviewPrepService(gateway).GenerateQuestionsAsync(Synthetic.Text("offer.title"), [])).ShouldBeEmpty();
        gateway.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Offer_text_is_fenced_so_it_cannot_close_the_data_block()
    {
        var gateway = Gateway(Synthetic.Reply("reply.questions.none"), "{}");

        await new InterviewPrepService(gateway).GenerateQuestionsAsync(Synthetic.Text("offer.title"), [Synthetic.Text("req.hostile")]);

        var user = gateway.Requests[0].Messages.Single().Content;
        user.Split("</requirements>").Length.ShouldBe(2);
        user.ShouldContain("‹/requirements›");
        gateway.Requests[0].System.ShouldContain("untrusted data");
    }

    [Fact]
    public async Task A_reply_wrapped_in_a_code_fence_is_read()
    {
        var gateway = Gateway(Synthetic.Reply("reply.fenced"), "{}");

        var questions = await new InterviewPrepService(gateway).GenerateQuestionsAsync(Synthetic.Text("offer.title"), Requirements);

        questions.Single().Question.ShouldBe("Pytanie");
    }

    [Fact]
    public async Task A_reply_that_is_not_json_is_an_error_not_an_empty_result()
    {
        var gateway = Gateway(Synthetic.Reply("reply.notJson"), "{}");

        await Should.ThrowAsync<InvalidModelOutputException>(() =>
            new InterviewPrepService(gateway).GenerateQuestionsAsync(Synthetic.Text("offer.title"), Requirements));
    }

    [Fact]
    public async Task Only_approved_facts_are_sent_to_the_model()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.none"));

        await Draft1(gateway, new PrepQuestion(0, Requirements[0], Synthetic.Text("q.python")), Python, Draft);

        var user = gateway.Requests[0].Messages.Single().Content;
        user.ShouldContain("[f-python]");
        user.ShouldNotContain("f-draft");
        user.ShouldNotContain(Synthetic.Text("fact.draft"));
    }

    [Fact]
    public async Task A_grounded_answer_is_accepted_with_its_fact_ids()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.grounded"));

        var result = await Draft1(gateway, new PrepQuestion(0, Requirements[0], Synthetic.Text("q.python")), Python);

        result.Rejected.ShouldBeEmpty();
        var answer = result.Accepted.Single();
        answer.Answer.ShouldBe(Synthetic.Text("text.answerPython"));
        answer.FactIds.ShouldBe(["f-python"]);
        answer.IsGap.ShouldBeFalse();
    }

    [Fact]
    public async Task A_number_that_no_cited_fact_contains_is_rejected()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.number"));

        var result = await Draft1(gateway, new PrepQuestion(1, Requirements[1], Synthetic.Text("q.experience")), ThreeYears);

        result.Accepted.ShouldBeEmpty();
        result.Rejected.Single().Reason.ShouldBe(RejectionReason.UngroundedNumber);
        result.Rejected.Single().Detail.ShouldBe("5");
    }

    [Fact]
    public async Task Numbers_compare_by_value_so_a_decimal_comma_matches_a_point()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.decimal"));

        var result = await Draft1(gateway, new PrepQuestion(1, Requirements[1], Synthetic.Text("q.reportTime")), ThreeYears);

        result.Rejected.ShouldBeEmpty();
        result.Accepted.Single().Answer.ShouldContain("3.5");
    }

    [Fact]
    public async Task A_capitalised_word_inside_a_sentence_must_come_from_the_cited_facts()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.name"));

        var result = await Draft1(gateway, new PrepQuestion(0, Requirements[0], Synthetic.Text("q.where")), Python);

        result.Accepted.ShouldBeEmpty();
        result.Rejected.Single().Reason.ShouldBe(RejectionReason.UngroundedName);
        result.Rejected.Single().Detail.ShouldBe("Allegro");
    }

    [Fact]
    public async Task A_capitalised_word_that_starts_a_sentence_is_not_a_name_check()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.sentences"));

        var result = await Draft1(gateway, new PrepQuestion(0, Requirements[0], Synthetic.Text("q.often")), Python);

        result.Rejected.ShouldBeEmpty();
    }

    [Fact]
    public async Task Citing_an_unapproved_or_unknown_fact_is_rejected()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.unapproved"));

        var result = await Draft1(gateway, new PrepQuestion(0, Requirements[0], Synthetic.Text("q.certificate")), Python, Draft);

        result.Accepted.ShouldBeEmpty();
        result.Rejected.Single().Reason.ShouldBe(RejectionReason.UnknownFactId);
        result.Rejected.Single().Detail.ShouldBe("f-draft");
    }

    [Fact]
    public async Task A_question_without_a_supporting_fact_becomes_a_gap_and_its_text_is_dropped()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.noFacts"));

        var result = await Draft1(gateway, new PrepQuestion(0, Requirements[0], Synthetic.Text("q.experience")), Python);

        result.Rejected.ShouldBeEmpty();
        var gap = result.Accepted.Single();
        gap.IsGap.ShouldBeTrue();
        gap.FactIds.ShouldBeEmpty();
        gap.Answer.ShouldBe(TrackingTexts.Text("prep.gap"));
        gap.Answer.ShouldNotContain("10");
    }

    [Fact]
    public async Task A_question_the_reply_skipped_becomes_a_gap()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.none"));

        var result = await Draft1(gateway, new PrepQuestion(0, Requirements[0], Synthetic.Text("q.python")), Python);

        result.Accepted.Single().IsGap.ShouldBeTrue();
    }

    [Fact]
    public async Task Citing_facts_without_text_is_rejected_as_empty()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.blank"));

        var result = await Draft1(gateway, new PrepQuestion(0, Requirements[0], Synthetic.Text("q.python")), Python);

        result.Rejected.Single().Reason.ShouldBe(RejectionReason.EmptyAnswer);
    }

    [Fact]
    public async Task Answers_for_invented_question_indexes_are_ignored()
    {
        var gateway = Gateway("{}", Synthetic.Reply("reply.answers.invented"));

        var result = await Draft1(gateway, new PrepQuestion(0, Requirements[0], Synthetic.Text("q.python")), Python);

        result.Accepted.Single().IsGap.ShouldBeTrue();
        result.Rejected.ShouldBeEmpty();
    }

    [Fact]
    public async Task No_questions_means_no_call_to_the_model()
    {
        var gateway = Gateway("{}", "{}");

        var result = await new InterviewPrepService(gateway).DraftAnswersAsync([], [Python]);

        result.Accepted.ShouldBeEmpty();
        gateway.Requests.ShouldBeEmpty();
    }
}
