using System.Text.Json;
using Kariera.Host.Services;
using Shouldly;
using Xunit;

namespace Kariera.Host.Tests;

/// <summary>The synthetic demo data must obey the product rules too: every fact has a verbatim quote from its source, and the quotes that offers and directions show are the facts' quotes.</summary>
public class DemoDataTests
{
    private static JsonElement Demo()
    {
        using var s = typeof(HostText).Assembly.GetManifestResourceStream("Kariera.Host.Resources.demo.pl.json")!;
        return JsonDocument.Parse(s).RootElement.Clone();
    }

    private static Dictionary<string, string> FactQuotes() => Demo().GetProperty("facts").EnumerateArray().ToDictionary(f => f.GetProperty("id").GetString()!, f => f.GetProperty("quote").GetString()!);

    [Fact]
    public void Every_fact_quote_is_a_verbatim_part_of_the_source_text()
    {
        var source = Demo().GetProperty("source").GetProperty("text").GetString()!;
        foreach (var (id, quote) in FactQuotes()) source.ShouldContain(quote, Case.Sensitive, $"fact {id}");
    }

    [Fact]
    public void Offer_requirements_and_direction_evidence_quote_the_fact_they_point_to()
    {
        var quotes = FactQuotes();
        var demo = Demo();
        foreach (var offer in demo.GetProperty("offers").EnumerateArray())
            foreach (var r in offer.GetProperty("requirements").EnumerateArray().Where(r => r.GetProperty("factId").ValueKind == JsonValueKind.String))
                r.GetProperty("quote").GetString().ShouldBe(quotes[r.GetProperty("factId").GetString()!], offer.GetProperty("id").GetString());
        foreach (var d in demo.GetProperty("directions").EnumerateArray())
        {
            d.GetProperty("evidence").GetArrayLength().ShouldBeGreaterThan(0);
            d.GetProperty("demandSource").ValueKind.ShouldBe(JsonValueKind.String);
            foreach (var e in d.GetProperty("evidence").EnumerateArray()) e.GetProperty("quote").GetString().ShouldBe(quotes[e.GetProperty("factId").GetString()!]);
        }
    }

    [Fact]
    public void Every_requirement_that_is_met_has_evidence_and_every_gap_is_explained()
    {
        foreach (var offer in Demo().GetProperty("offers").EnumerateArray())
            foreach (var r in offer.GetProperty("requirements").EnumerateArray())
            {
                var state = r.GetProperty("state").GetString();
                if (state == "met") r.GetProperty("factId").ValueKind.ShouldBe(JsonValueKind.String);
                else r.GetProperty("gap").ValueKind.ShouldBe(JsonValueKind.String);
            }
    }

    [Fact]
    public void Applications_point_to_existing_offers_and_nothing_looks_like_real_personal_data()
    {
        var demo = Demo();
        var offers = demo.GetProperty("offers").EnumerateArray().Select(o => o.GetProperty("id").GetString()).ToHashSet();
        foreach (var a in demo.GetProperty("applications").EnumerateArray()) offers.ShouldContain(a.GetProperty("offerId").GetString());
        var text = demo.GetRawText();
        System.Text.RegularExpressions.Regex.IsMatch(text, @"\b\d{11}\b").ShouldBeFalse("no PESEL-like numbers");
        System.Text.RegularExpressions.Regex.IsMatch(text, @"[\w.]+@[\w.]+\.\w+").ShouldBeFalse("no e-mail addresses");
        text.ShouldNotContain("http://");
        foreach (var o in demo.GetProperty("offers").EnumerateArray().Where(o => o.GetProperty("url").ValueKind == JsonValueKind.String))
            new Uri(o.GetProperty("url").GetString()!).Host.ShouldEndWith(".example");
    }
}
