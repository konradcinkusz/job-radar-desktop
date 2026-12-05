using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kariera.Offers.Text;

namespace Kariera.Offers;

/// <summary>A suspicious-offer rule as configured in the embedded resource: folded patterns plus the Polish reason and provision note.</summary>
internal sealed record RuleConfig(IReadOnlyList<Regex> Patterns, string Reason, string Reference);

/// <summary>
/// Everything language-specific that code needs (pattern lists, stop words, fallback texts), loaded once from the embedded
/// <c>offers.pl.json</c>. Patterns are folded with <see cref="TextNormalizer.Fold"/> so they run against folded text.
/// </summary>
internal sealed class OfferResources
{
    private static readonly Lazy<OfferResources> Instance = new(Load);
    public static OfferResources Default => Instance.Value;

    private readonly JsonElement _root;
    private OfferResources(JsonElement root) { _root = root; }

    public IReadOnlySet<string> StopWords { get; private set; } = new HashSet<string>();
    public IReadOnlySet<string> GenericTokens { get; private set; } = new HashSet<string>();
    public IReadOnlyDictionary<string, string> Aliases { get; private set; } = new Dictionary<string, string>();
    public IReadOnlyList<string> CompanySuffixes { get; private set; } = [];
    public IReadOnlyList<string> TitleLabels { get; private set; } = [];
    public IReadOnlyList<string> CompanyLabels { get; private set; } = [];
    public IReadOnlyList<string> LocationLabels { get; private set; } = [];
    public IReadOnlyList<string> SalaryLabels { get; private set; } = [];
    public IReadOnlyList<string> RemoteMarkers { get; private set; } = [];
    public IReadOnlyList<string> NoiseTokens { get; private set; } = [];
    public IReadOnlySet<string> YearUnits { get; private set; } = new HashSet<string>();
    public IReadOnlyList<string> ValidThroughMarkers { get; private set; } = [];
    public IReadOnlyList<string> Currencies { get; private set; } = [];
    public IReadOnlyList<string> HourMarkers { get; private set; } = [];
    public IReadOnlyList<string> DayMarkers { get; private set; } = [];
    public IReadOnlyList<string> WeekMarkers { get; private set; } = [];
    public IReadOnlyList<Regex> InjectionPatterns { get; private set; } = [];
    public string InjectionPlaceholder { get; private set; } = "";
    public RuleConfig UpfrontFee { get; private set; } = null!;
    public RuleConfig PersonalData { get; private set; } = null!;
    public RuleConfig Messenger { get; private set; } = null!;
    public RuleConfig InvestmentMlm { get; private set; } = null!;
    public RuleConfig NoPayVague { get; private set; } = null!;
    public IReadOnlyList<Regex> VaguePatterns { get; private set; } = [];
    public IReadOnlyList<Regex> PayPatterns { get; private set; } = [];
    public int ShortDescriptionChars { get; private set; }
    public (string Reason, string Reference) PayAboveMarket { get; private set; }

    /// <summary>Fallback text by key; the key is a stable identifier, the text is Polish.</summary>
    public string Text(string key, params object[] args)
    {
        var format = _root.GetProperty("texts").GetProperty(key).GetString()!;
        return args.Length == 0 ? format : string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args);
    }

    private static OfferResources Load()
    {
        using var stream = typeof(OfferResources).Assembly.GetManifestResourceStream("offers.pl.json")
            ?? throw new InvalidOperationException("Embedded resource offers.pl.json is missing.");
        var root = JsonDocument.Parse(stream).RootElement.Clone();
        var r = new OfferResources(root);
        r.StopWords = Strings(root, "stopwords").Select(TextNormalizer.Fold).ToHashSet();
        r.GenericTokens = Strings(root, "genericTokens").Select(TextNormalizer.Fold).ToHashSet();
        r.Aliases = root.GetProperty("aliases").EnumerateObject().ToDictionary(p => TextNormalizer.Fold(p.Name), p => TextNormalizer.Fold(p.Value.GetString()!));
        r.CompanySuffixes = Strings(root, "companySuffixes").Select(TextNormalizer.Fold).ToList();
        var imp = root.GetProperty("import");
        r.TitleLabels = Strings(imp, "titleLabels").Select(TextNormalizer.Fold).ToList();
        r.CompanyLabels = Strings(imp, "companyLabels").Select(TextNormalizer.Fold).ToList();
        r.LocationLabels = Strings(imp, "locationLabels").Select(TextNormalizer.Fold).ToList();
        r.SalaryLabels = Strings(imp, "salaryLabels").Select(TextNormalizer.Fold).ToList();
        r.RemoteMarkers = Strings(imp, "remoteMarkers").Select(TextNormalizer.Fold).ToList();
        r.NoiseTokens = Strings(imp, "noiseTokens").Select(TextNormalizer.Fold).ToList();
        r.YearUnits = Strings(root, "yearUnits").Select(TextNormalizer.Fold).ToHashSet();
        r.ValidThroughMarkers = Strings(root, "validThroughMarkers").Select(TextNormalizer.Fold).ToList();
        var salary = root.GetProperty("salary");
        r.Currencies = Strings(salary, "currencies").Select(TextNormalizer.Fold).ToList();
        r.HourMarkers = Strings(salary, "hourMarkers").Select(TextNormalizer.Fold).ToList();
        r.DayMarkers = Strings(salary, "dayMarkers").Select(TextNormalizer.Fold).ToList();
        r.WeekMarkers = Strings(salary, "weekMarkers").Select(TextNormalizer.Fold).ToList();
        var inj = root.GetProperty("injection");
        r.InjectionPlaceholder = inj.GetProperty("placeholder").GetString()!;
        r.InjectionPatterns = Regexes(inj, "patterns");
        var s = root.GetProperty("suspicious");
        r.UpfrontFee = Rule(s.GetProperty("upfrontFee"), "patterns");
        r.PersonalData = Rule(s.GetProperty("personalDataDemand"), "patterns");
        r.Messenger = Rule(s.GetProperty("messengerOnly"), "patterns");
        r.InvestmentMlm = Rule(s.GetProperty("investmentMlm"), "patterns");
        var vague = s.GetProperty("noPayVagueRole");
        r.NoPayVague = new RuleConfig([], vague.GetProperty("reason").GetString()!, vague.GetProperty("reference").GetString()!);
        r.VaguePatterns = Regexes(vague, "vaguePatterns");
        r.PayPatterns = Regexes(vague, "payPatterns");
        r.ShortDescriptionChars = vague.GetProperty("shortDescriptionChars").GetInt32();
        var high = s.GetProperty("payFarAboveMarket");
        r.PayAboveMarket = (high.GetProperty("reason").GetString()!, high.GetProperty("reference").GetString()!);
        return r;
    }

    private static IEnumerable<string> Strings(JsonElement parent, string name) => parent.GetProperty(name).EnumerateArray().Select(e => e.GetString()!);

    private static List<Regex> Regexes(JsonElement parent, string name) =>
        Strings(parent, name).Select(p => new Regex(TextNormalizer.Fold(p), RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(1))).ToList();

    private static RuleConfig Rule(JsonElement e, string patternsName) =>
        new(Regexes(e, patternsName), e.GetProperty("reason").GetString()!, e.GetProperty("reference").GetString()!);
}
