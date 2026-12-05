using System.Text.Json;
using Kariera.Profile.Safety;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Safety;

public class CrisisProtocolTests
{
    private readonly CrisisDetector _detector = new();

    [Fact]
    public void Every_crisis_sentence_is_detected_in_its_category()
    {
        foreach (var c in SafetyFixtures.Crisis())
        {
            var a = _detector.Assess(c.Text);
            a.ShouldNotBeNull($"not detected: category {c.Category}");
            a.Category.ToString().ShouldBe(c.Category, $"rule {a.RuleId}");
        }
    }

    [Fact]
    public void Ordinary_template_sentences_raise_no_false_positive()
    {
        var sentences = SafetyFixtures.Ordinary();
        sentences.Length.ShouldBeGreaterThanOrEqualTo(50);
        var flagged = sentences.Select(s => (s, a: _detector.Assess(s))).Where(x => x.a is not null).Select(x => x.a!.RuleId).ToList();
        flagged.ShouldBeEmpty();
    }

    [Fact]
    public void Despair_wins_over_the_other_categories()
    {
        _detector.Assess(SafetyFixtures.Crisis().Last().Text)!.Category.ShouldBe(CrisisCategory.Despair);
    }

    [Fact]
    public void Empty_input_is_no_crisis()
    {
        _detector.Assess(null).ShouldBeNull();
        _detector.Assess("   ").ShouldBeNull();
    }

    [Fact]
    public void Assessment_and_card_never_contain_the_triggering_text()
    {
        foreach (var c in SafetyFixtures.Crisis())
        {
            var a = _detector.Assess(c.Text)!;
            var dump = JsonSerializer.Serialize(a) + JsonSerializer.Serialize(_detector.CardFor(a.Category)) + a;
            dump.ToLowerInvariant().ShouldNotContain(c.Text.ToLowerInvariant().TrimEnd('.'));
        }
    }

    [Fact]
    public void Cards_exist_for_every_category_are_fixed_and_marked_to_verify()
    {
        foreach (var cat in Enum.GetValues<CrisisCategory>())
        {
            var card = _detector.CardFor(cat);
            card.Title.ShouldNotBeNullOrWhiteSpace();
            card.Body.ShouldNotBeNullOrWhiteSpace();
            card.Contacts.ShouldNotBeEmpty();
            card.Verification.ShouldContain("TO-VERIFY");
            card.Verification.ShouldContain("psychologist");
        }
        _detector.CardFor(CrisisCategory.Despair).Contacts.ShouldContain(c => c.Phone == "112");
    }
}
