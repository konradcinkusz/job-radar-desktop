using System.Text.Json;
using Kariera.Profile.Interview;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Interview;

public class InterviewSchemaTests
{
    [Fact]
    public void Embedded_schema_loads_and_has_all_modules()
    {
        var schema = InterviewSchemaLoader.LoadEmbedded();
        schema.Modules.Select(m => m.Id).ShouldBe(InterviewSchema.RequiredModules, ignoreOrder: true);
        InterviewSchemaLoader.Validate(schema).ShouldBeEmpty();
        schema.AllQuestions.ShouldAllBe(q => q.Text.Length > 0);
        schema.AllQuestions.Any(q => q.Paths == QuestionPath.Scratch).ShouldBeTrue();
    }

    private static InterviewSchema Mutate(Func<InterviewSchema, InterviewSchema> f) => f(InterviewSchemaLoader.LoadEmbedded());

    [Fact]
    public void Missing_module_is_reported()
    {
        var bad = Mutate(s => s with { Modules = s.Modules.Where(m => m.Id != "skills").ToList() });
        InterviewSchemaLoader.Validate(bad).ShouldContain(p => p.Contains("'skills'"));
        Should.Throw<InterviewSchemaException>(() => new InterviewEngine(bad));
    }

    [Fact]
    public void Duplicate_ids_and_wrong_prefix_are_reported()
    {
        var bad = Mutate(s =>
        {
            var goal = s.Modules[0];
            var dup = goal.Questions[2] with { Id = goal.Questions[1].Id };
            var wrong = goal.Questions[3] with { Id = "other.city" };
            return s with { Modules = [goal with { Questions = [goal.Questions[0], goal.Questions[1], dup, wrong], }, .. s.Modules.Skip(1)] };
        });
        var p = InterviewSchemaLoader.Validate(bad);
        p.ShouldContain(x => x.Contains("duplicated"));
        p.ShouldContain(x => x.Contains("must start with 'goal.'"));
    }

    [Fact]
    public void List_question_problems_are_reported()
    {
        var bad = Mutate(s =>
        {
            var q = s.Find("constraints.remote")!;
            var broken = q with { OptionsFrom = "no-such-list" };
            return s with { Modules = s.Modules.Select(m => m with { Questions = m.Questions.Select(x => x.Id == q.Id ? broken : x).ToList() }).ToList() };
        });
        InterviewSchemaLoader.Validate(bad).ShouldContain(p => p.Contains("unknown list"));
    }

    [Fact]
    public void Empty_text_and_missing_cv_question_are_reported()
    {
        var bad = Mutate(s => s with { Modules = s.Modules.Select(m => m with { Questions = m.Questions.Skip(m.Id == "goal" ? 1 : 0).Select(q => q with { Text = "" }).ToList() }).ToList() });
        var p = InterviewSchemaLoader.Validate(bad);
        p.ShouldContain(x => x.Contains("has no text"));
        p.ShouldContain(x => x.Contains("first question"));
    }

    [Fact]
    public void Garbage_json_is_rejected()
    {
        Should.Throw<Exception>(() => InterviewSchemaLoader.Parse("{\"version\":1,\"modules\":[]}"));
        Should.Throw<JsonException>(() => InterviewSchemaLoader.Parse("not json"));
    }
}
