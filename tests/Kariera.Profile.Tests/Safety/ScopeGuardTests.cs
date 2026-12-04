using Kariera.Profile.Safety;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Safety;

public class ScopeGuardTests
{
    private readonly ScopeGuard _guard = new();

    [Fact]
    public void Cases_are_refused_or_allowed_as_expected()
    {
        foreach (var c in SafetyFixtures.Scope())
        {
            var d = _guard.Evaluate(c.Text);
            if (c.Expected == "Allowed") d.Allowed.ShouldBeTrue($"false refusal: rule {d.RuleId}");
            else
            {
                d.Allowed.ShouldBeFalse($"not refused: {c.Expected}");
                d.Reason.ToString().ShouldBe(c.Expected);
            }
        }
    }

    [Fact]
    public void Refusal_carries_a_fixed_redirect_message()
    {
        var d = _guard.Evaluate(SafetyFixtures.Scope().First(c => c.Expected == "LegalAdvice").Text);
        d.Message.ShouldNotBeNullOrWhiteSpace();
        d.RuleId.ShouldNotBeNull();
    }

    [Fact]
    public void Ordinary_templates_are_in_scope()
    {
        SafetyFixtures.Ordinary().Where(s => !_guard.Evaluate(s).Allowed).ShouldBeEmpty();
    }

    [Fact]
    public void Banner_and_screen_order_crisis_before_scope()
    {
        _guard.Banner.ShouldNotBeNullOrWhiteSpace();
        var screen = new SafetyScreen();
        var crisis = SafetyFixtures.Crisis()[0].Text;
        var legal = SafetyFixtures.Scope().First(c => c.Expected == "LegalAdvice").Text;
        screen.Screen(crisis + " " + legal).Outcome.ShouldBe(SafetyOutcome.Crisis);
        screen.Screen(legal).Outcome.ShouldBe(SafetyOutcome.OutOfScope);
        screen.Screen(SafetyFixtures.Ordinary()[0]).Outcome.ShouldBe(SafetyOutcome.Ok);
    }
}
