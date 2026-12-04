using System.Globalization;
using System.Text.RegularExpressions;
using Kariera.Offers.Text;

namespace Kariera.Offers.Scoring;

/// <summary>An amount found in an offer text, converted to a monthly figure. <see cref="Snippet"/> is the verbatim text it came from.</summary>
public sealed record SalaryFigure(decimal MonthlyMin, decimal MonthlyMax, string Snippet);

/// <summary>Parses PLN amounts ("5 000 - 7 000 zl", "40 zl/h", "12k PLN") into monthly figures by code. Other currencies are ignored.</summary>
public static class SalaryParser
{
    private const decimal HoursPerMonth = 168m, DaysPerMonth = 21m, WeeksPerMonth = 4.33m;
    private const string Num = @"\d{1,3}(?:[  .]\d{3})+(?:,\d{1,2})?|\d+(?:[.,]\d{1,2})?";

    private static readonly Lazy<Regex> Pattern = new(() =>
    {
        var cur = string.Join('|', OfferResources.Default.Currencies.Select(Regex.Escape));
        return new Regex($@"(?<a>{Num})\s*(?<ak>k\b)?(?:\s*(?:-|–|—|do|to)\s*(?<b>{Num})\s*(?<bk>k\b)?)?\s*(?:{cur})\b(?<tail>.{{0,24}})",
            RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    });

    public static IReadOnlyList<SalaryFigure> Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var res = OfferResources.Default;
        var folded = TextNormalizer.Fold(text);
        var list = new List<SalaryFigure>();
        foreach (Match m in Pattern.Value.Matches(folded))
        {
            var a = Amount(m.Groups["a"].Value) * (m.Groups["ak"].Success ? 1000m : 1m);
            var b = m.Groups["b"].Success ? Amount(m.Groups["b"].Value) * (m.Groups["bk"].Success || (m.Groups["ak"].Success && Amount(m.Groups["b"].Value) < 1000m) ? 1000m : 1m) : a;
            if (m.Groups["bk"].Success && !m.Groups["ak"].Success && a < 1000m) a *= 1000m;
            var tail = m.Groups["tail"].Value;
            var factor = res.HourMarkers.Any(tail.Contains) ? HoursPerMonth
                : res.DayMarkers.Any(tail.Contains) ? DaysPerMonth
                : res.WeekMarkers.Any(tail.Contains) ? WeeksPerMonth : 1m;
            var lo = Math.Min(a, b) * factor;
            var hi = Math.Max(a, b) * factor;
            list.Add(new(lo, hi, text.Substring(m.Index, m.Length - m.Groups["tail"].Length).Trim()));
        }
        return list;
    }

    /// <summary>The highest monthly figure mentioned, or null.</summary>
    public static decimal? MaxMonthly(params string?[] texts)
    {
        var all = texts.SelectMany(Parse).ToList();
        return all.Count == 0 ? null : all.Max(f => f.MonthlyMax);
    }

    private static decimal Amount(string s)
    {
        if (Regex.IsMatch(s, @"^\d{1,3}([  .]\d{3})+(,\d+)?$"))
            s = Regex.Replace(s, @"[  .]", "").Replace(',', '.');
        else s = s.Replace(',', '.');
        return decimal.Parse(s, NumberStyles.Number, CultureInfo.InvariantCulture);
    }
}
