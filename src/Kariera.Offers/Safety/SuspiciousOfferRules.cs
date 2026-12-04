using System.Text.RegularExpressions;
using Kariera.Core.Domain;
using Kariera.Offers.Scoring;
using Kariera.Offers.Text;

namespace Kariera.Offers.Safety;

public enum SuspicionRule { UpfrontFee, NoPayVagueRole, PayFarAboveMarket, PersonalDataDemand, MessengerOnlyContact, InvestmentOrMlm }

/// <summary>
/// One warning from a rule. <see cref="Reason"/> says what in the offer triggered it, <see cref="Reference"/> is the provision or source note
/// (marked TO-VERIFY until a lawyer confirms it) and <see cref="Evidence"/> is the verbatim text. A finding is a warning, never a verdict on the employer.
/// </summary>
public sealed record SuspicionFinding(SuspicionRule Rule, string Reason, string Reference, string Evidence);

/// <summary>Tunable thresholds. The default ceiling is a crude placeholder for "far above market" and needs calibration on wage data (TO-VERIFY).</summary>
public sealed record SuspiciousRuleOptions(decimal VagueRolePayCeilingMonthly = 15_000m);

/// <summary>Suspicious-offer rules, all decided by code on the offer text; no model is involved.</summary>
public static partial class SuspiciousOfferRules
{
    public static IReadOnlyList<SuspicionFinding> Evaluate(Offer offer, SuspiciousRuleOptions? options = null)
    {
        options ??= new();
        var res = OfferResources.Default;
        var text = string.Join('\n', offer.Title, offer.Description, offer.Salary ?? "");
        var folded = TextNormalizer.Fold(text);
        var findings = new List<SuspicionFinding>();

        void Add(SuspicionRule rule, string reason, string reference, string evidence) => findings.Add(new(rule, reason, reference, evidence));

        if (FirstMatch(res.UpfrontFee.Patterns, folded, text) is { } fee)
            Add(SuspicionRule.UpfrontFee, res.UpfrontFee.Reason, res.UpfrontFee.Reference, fee);

        var vague = IsVagueRole(offer, text, folded, out var vagueEvidence);
        var hasPay = !string.IsNullOrWhiteSpace(offer.Salary) || SalaryParser.Parse(text).Count > 0 || res.PayPatterns.Any(p => p.IsMatch(folded));
        if (!hasPay && vague)
            Add(SuspicionRule.NoPayVagueRole, res.NoPayVague.Reason, res.NoPayVague.Reference, vagueEvidence);

        if (vague && SalaryParser.Parse(text).MaxBy(f => f.MonthlyMax) is { } top && top.MonthlyMax > options.VagueRolePayCeilingMonthly)
            Add(SuspicionRule.PayFarAboveMarket, res.PayAboveMarket.Reason, res.PayAboveMarket.Reference, top.Snippet);

        if (FirstMatch(res.PersonalData.Patterns, folded, text) is { } data)
            Add(SuspicionRule.PersonalDataDemand, res.PersonalData.Reason, res.PersonalData.Reference, data);

        if (FirstMatch(res.Messenger.Patterns, folded, text) is { } messenger && !HasOtherContact(offer, text))
            Add(SuspicionRule.MessengerOnlyContact, res.Messenger.Reason, res.Messenger.Reference, messenger);

        if (FirstMatch(res.InvestmentMlm.Patterns, folded, text) is { } mlm)
            Add(SuspicionRule.InvestmentOrMlm, res.InvestmentMlm.Reason, res.InvestmentMlm.Reference, mlm);

        return findings;
    }

    /// <summary>A role is vague when the text uses catch-all wording or is too short to describe any duties.</summary>
    private static bool IsVagueRole(Offer offer, string text, string folded, out string evidence)
    {
        var res = OfferResources.Default;
        var m = res.VaguePatterns.Select(p => p.Match(folded)).FirstOrDefault(x => x.Success);
        if (m is not null) { evidence = text.Substring(m.Index, m.Length); return true; }
        if (offer.Description.Trim().Length < res.ShortDescriptionChars) { evidence = offer.Description.Trim(); return true; }
        evidence = "";
        return false;
    }

    private static string? FirstMatch(IReadOnlyList<Regex> patterns, string folded, string original)
    {
        foreach (var p in patterns)
        {
            var m = p.Match(folded);
            if (m.Success) return original.Substring(m.Index, m.Length);
        }
        return null;
    }

    private static bool HasOtherContact(Offer offer, string text)
    {
        if (EmailRegex().IsMatch(text)) return true;
        foreach (Match m in UrlRegex().Matches(text))
        {
            var folded = TextNormalizer.Fold(m.Value);
            if (!OfferResources.Default.Messenger.Patterns.Any(p => p.IsMatch(folded)) && !folded.Contains("wa.me", StringComparison.Ordinal) && !folded.Contains("t.me", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();
}
