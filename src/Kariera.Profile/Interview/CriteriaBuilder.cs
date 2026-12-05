using System.Globalization;
using Kariera.Core.Domain;

namespace Kariera.Profile.Interview;

/// <summary>Turns interview answers into <see cref="SearchCriteria"/>, by code only.
/// Keywords: the occupations the person wrote first, then keywords of chosen licences, and for people without a CV of chosen casual work, care and volunteering.
/// Exclusions: the person's own words plus the exclusions of chosen limits. Region: the region label, null for the whole country. RemoteOk is true for "only remote" and "either"
/// (the strict remote-only preference is kept in the answer, <c>constraints.remote</c>, for the offer filter). ContractTypes are the stable ids employment, mandate, specific-task, b2b, temporary; empty means any.
/// Threshold comes from the chosen precision (75, 60 or 45).</summary>
public static class CriteriaBuilder
{
    private const int MaxKeywords = 20;
    private const int DefaultThreshold = 60;

    public static SearchCriteria Build(InterviewSchema schema, InterviewSession s)
    {
        IEnumerable<string> KeywordsOf(string questionId)
        {
            var q = schema.Find(questionId);
            if (q is null) return [];
            var opts = schema.OptionsOf(q);
            return s.ValuesOf(questionId).SelectMany(v => opts.FirstOrDefault(o => o.Id == v)?.Keywords ?? []);
        }

        var keywords = s.ValuesOf("goal.occupations")
            .Concat(KeywordsOf("skills.licences"))
            .Concat(s.FromScratch ? KeywordsOf("experience.casual").Concat(KeywordsOf("experience.caregiving")).Concat(KeywordsOf("experience.volunteering")) : [])
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxKeywords).ToList();

        var limits = schema.OptionsOf(schema.Find("constraints.limits")!);
        var exclude = s.ValuesOf("constraints.exclusions")
            .Concat(s.ValuesOf("constraints.limits").SelectMany(v => limits.FirstOrDefault(o => o.Id == v)?.Exclude ?? []))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var regionId = s.ValuesOf("goal.region").FirstOrDefault();
        var region = regionId is null or "all" ? null : schema.OptionsOf(schema.Find("goal.region")!).FirstOrDefault(o => o.Id == regionId)?.Label;
        var city = s.ValuesOf("goal.city").FirstOrDefault();

        var contracts = s.ValuesOf("constraints.contracts").Where(c => c != "any").ToList();

        decimal? minPay = s.ValuesOf("expectations.min_pay").FirstOrDefault() is { } p && decimal.TryParse(p, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : null;

        var thresholdId = s.ValuesOf("expectations.threshold").FirstOrDefault();
        var threshold = schema.OptionsOf(schema.Find("expectations.threshold")!).FirstOrDefault(o => o.Id == thresholdId)?.Value is { } tv
            && int.TryParse(tv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) ? t : DefaultThreshold;

        var remote = s.ValuesOf("constraints.remote").FirstOrDefault();
        return new SearchCriteria(keywords, exclude, region, city, remote is "only" or "ok", contracts, minPay, threshold);
    }
}
