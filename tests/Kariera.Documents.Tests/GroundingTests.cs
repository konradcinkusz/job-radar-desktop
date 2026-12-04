using Shouldly;
using Xunit;

namespace Kariera.Documents.Tests;

public class GroundingTests
{
    private readonly FactsFixture _fx = TestData.Load();
    private GroundingResult Check(string text, params string[] ids) => Grounding.Check(text, ids, _fx.Facts);

    [Fact]
    public void Grounded_text_is_accepted() =>
        Check("Kompletowal zamowienia w firmie Hurtownia Zieleniak w latach 2019 i 2022", "f1").IsGrounded.ShouldBeTrue();

    [Fact]
    public void Invented_number_is_rejected() =>
        Check("Kompletowal 500 zamowien dziennie w firmie Hurtownia Zieleniak", "f1").Problems.ShouldContain(p => p.Contains("'500'"));

    [Fact]
    public void Invented_date_is_rejected() =>
        Check("Pracowal w firmie Hurtownia Zieleniak od 2015", "f1").IsGrounded.ShouldBeFalse();

    [Fact]
    public void Invented_employer_is_rejected() =>
        Check("Pracowal w firmie Lidl jako kompletator", "f1").Problems.ShouldContain(p => p.Contains("'Lidl'"));

    [Fact]
    public void Employer_from_another_fact_is_not_accepted_unless_cited() =>
        Check("Pracowal w firmie Spedycja Nordlog", "f1").IsGrounded.ShouldBeFalse();

    [Fact]
    public void Invented_acronym_is_rejected_even_at_sentence_start() =>
        Check("SAP znal dobrze. Hurtownia Zieleniak", "f1").Problems.ShouldContain(p => p.Contains("'SAP'"));

    [Fact]
    public void Unknown_fact_id_is_rejected() =>
        Check("Praca", "nope").Problems.ShouldContain(p => p.Contains("unknown fact id"));

    [Fact]
    public void Unapproved_fact_is_rejected() =>
        Check("Praca w firmie Fikcyjna", "f8").Problems.ShouldContain(p => p.Contains("not approved"));

    [Fact]
    public void Missing_fact_ids_are_rejected_when_required() =>
        Check("Praca").Problems.ShouldContain(p => p.Contains("no fact id"));

    [Fact]
    public void Inflected_name_is_tolerated() =>
        Check("Pracowal w Spedycji Nordlog", "f2").IsGrounded.ShouldBeTrue();

    [Fact]
    public void Extra_known_names_come_from_the_offer()
    {
        Grounding.Check("Aplikuje do firmy Dom Handlowy Kometa", ["f1"], _fx.Facts, [_fx.OfferPl.Company]).IsGrounded.ShouldBeTrue();
        Check("Aplikuje do firmy Dom Handlowy Kometa", "f1").IsGrounded.ShouldBeFalse();
    }
}
