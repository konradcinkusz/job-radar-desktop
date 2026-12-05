namespace Kariera.Profile.Directions.Import;

/// <summary>
/// Command line for building and checking occupation packs; used by tools/Kariera.OccupationTool and by tests.
/// Exit codes: 0 done; 1 refused (bad input or an invalid pack, nothing written); 2 usage.
/// <c>build</c> refuses to run without <c>--licence-note</c>, because that note is stored in every entry of the pack.
/// </summary>
public static class OccupationPackCli
{
    private const string Usage = """
        kariera-occupations build    --esco-dir <dir> --licence-note <text> --retrieved-on <yyyy-mm-dd> --out <dir>
                                     [--demand <csv>] [--permits <csv>] [--trainings <csv>] [--support <csv>]
                                     [--source <text>] [--version <text>]
        kariera-occupations validate --pack <dir>

        <dir> for build holds occupations_pl.csv, skills_pl.csv and occupationSkillRelations.csv (ESCO exports, TO-VERIFY names).
        The output is <out>/pack.json. See docs/OCCUPATION-DATA.md for the table layouts and the licence note.

        """;

    private static readonly HashSet<string> BuildOptions =
        ["esco-dir", "licence-note", "retrieved-on", "out", "demand", "permits", "trainings", "support", "source", "version"];

    private static readonly HashSet<string> ValidateOptions = ["pack"];

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length == 0)
        {
            stderr.Write(Usage);
            return 2;
        }
        if (args[0] is "help" or "--help" or "-h")
        {
            stdout.Write(Usage);
            return 0;
        }

        var allowed = args[0] switch
        {
            "build" => BuildOptions,
            "validate" => ValidateOptions,
            _ => null,
        };
        if (allowed is null)
        {
            stderr.WriteLine($"error: unknown command '{args[0]}'.");
            stderr.Write(Usage);
            return 2;
        }

        if (!TryParseOptions(args[1..], allowed, out var options, out var problem))
        {
            stderr.WriteLine($"error: {problem}");
            return 2;
        }

        return args[0] == "build" ? Build(options, stdout, stderr) : Validate(options, stdout, stderr);
    }

    private static int Build(IReadOnlyDictionary<string, string> options, TextWriter stdout, TextWriter stderr)
    {
        if (!options.TryGetValue("licence-note", out var licence) || licence.Trim().Length == 0)
        {
            stderr.WriteLine("error: --licence-note is required. The note is stored in every entry of the pack: write what you verified about the licence of the source (TO-VERIFY if you have not checked).");
            return 2;
        }
        if (!options.TryGetValue("retrieved-on", out var retrievedOn) || !IsoDate.IsValid(retrievedOn))
        {
            stderr.WriteLine("error: --retrieved-on yyyy-mm-dd is required (the date you took the data from the source).");
            return 2;
        }
        if (!options.TryGetValue("out", out var outDir) || !options.TryGetValue("esco-dir", out var escoDir))
        {
            stderr.WriteLine("error: --esco-dir and --out are required.");
            return 2;
        }

        try
        {
            var esco = new EscoFiles(
                ReadRequired(escoDir, EscoConverter.OccupationsFile),
                ReadRequired(escoDir, EscoConverter.SkillsFile),
                ReadRequired(escoDir, EscoConverter.RelationsFile));
            var input = new PackBuildInput(
                Version: options.GetValueOrDefault("version", "local-" + retrievedOn),
                Pack: new Provenance(options.GetValueOrDefault("source", "local occupation pack build"), licence.Trim(), retrievedOn),
                Esco: esco,
                DemandCsv: ReadOptional(options, "demand"),
                PermitsCsv: ReadOptional(options, "permits"),
                TrainingsCsv: ReadOptional(options, "trainings"),
                SupportCsv: ReadOptional(options, "support"));

            var result = PackBuilder.Build(input);
            var issues = ExternalPackValidator.Validate(result.Pack);
            if (issues.Count > 0)
            {
                foreach (var issue in issues) stderr.WriteLine(issue.ToString());
                stderr.WriteLine($"error: the pack is not valid; nothing was written ({issues.Count} issue(s)).");
                return 1;
            }

            ExternalPackFile.Write(outDir, result.Pack);
            foreach (var warning in result.Warnings) stdout.WriteLine($"warning: {warning}");
            stdout.WriteLine($"wrote {ExternalOccupationCatalog.PackFileName}: {result.Pack.Occupations!.Count} occupations, {result.Pack.Skills!.Count} skills, {result.Pack.Permits!.Count} permits, {result.Pack.Trainings!.Count} trainings, {result.Pack.Support!.Count} support items.");
            return 0;
        }
        catch (ImportException ex)
        {
            stderr.WriteLine($"error {ex.Message}");
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine("error: a file or folder could not be read or written.");
            return 1;
        }
    }

    private static int Validate(IReadOnlyDictionary<string, string> options, TextWriter stdout, TextWriter stderr)
    {
        if (!options.TryGetValue("pack", out var folder))
        {
            stderr.WriteLine("error: --pack <dir> is required.");
            return 2;
        }
        var result = ExternalOccupationCatalog.TryLoad(folder);
        if (result.Pack is null)
        {
            foreach (var issue in result.Issues) stderr.WriteLine(issue.ToString());
            return 1;
        }
        stdout.WriteLine($"ok: {result.Pack.Occupations.Count} occupations, {result.Pack.Skills.Count} skills, {result.Pack.Permits.Count} permits.");
        return 0;
    }

    private static bool TryParseOptions(string[] args, HashSet<string> allowed, out Dictionary<string, string> options, out string problem)
    {
        options = new Dictionary<string, string>(StringComparer.Ordinal);
        problem = string.Empty;
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || args[i].Length <= 2)
            {
                problem = $"unexpected argument '{args[i]}'.";
                return false;
            }
            var name = args[i][2..];
            if (!allowed.Contains(name))
            {
                problem = $"unknown option '--{name}'.";
                return false;
            }
            if (i + 1 >= args.Length)
            {
                problem = $"option '--{name}' needs a value.";
                return false;
            }
            if (!options.TryAdd(name, args[++i]))
            {
                problem = $"option '--{name}' is given twice.";
                return false;
            }
        }
        return true;
    }

    private static string ReadRequired(string folder, string fileName) => File.ReadAllText(Path.Combine(folder, fileName), System.Text.Encoding.UTF8);

    private static string? ReadOptional(IReadOnlyDictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var path) ? File.ReadAllText(path, System.Text.Encoding.UTF8) : null;
}
