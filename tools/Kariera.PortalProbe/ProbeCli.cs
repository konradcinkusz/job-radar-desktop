using System.Text;
using System.Text.Json;

namespace Kariera.PortalProbe;

/// <summary>
/// Command line: <c>kariera-portal-probe &lt;folder&gt; [--json] [--hash]</c>.
/// Exit codes: 0 every tested portal is ok; 1 at least one tested portal is not ok; 2 usage problem (bad arguments, missing folder, no portal pages).
/// </summary>
public static class ProbeCli
{
    public const int ExitPass = 0;
    public const int ExitFail = 1;
    public const int ExitUsage = 2;

    public const string Usage =
        """
        kariera-portal-probe: checks adapters against pages you saved yourself. Reads local files only; makes no network calls.

        Usage: kariera-portal-probe <folder> [--json] [--hash]

          <folder>   a folder with saved pages named <portalId>-<anything>.html (see docs/PORTAL-VALIDATION.md)
          --json     print the machine-readable report instead of the table
          --hash     add a SHA-256 of each page to the report (identifies a page without storing it)

        Exit codes: 0 all tested portals ok, 1 a tested portal is below thresholds, 2 usage problem.

        """;

    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, DateTimeOffset? now = null)
    {
        var json = false;
        var hash = false;
        string? folder = null;
        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--json": json = true; break;
                case "--hash": hash = true; break;
                case "-h":
                case "--help":
                    stdout.Write(Usage);
                    return ExitPass;
                default:
                    if (arg.StartsWith('-') || folder is not null)
                    {
                        stderr.WriteLine($"Unexpected argument: {arg}");
                        stderr.Write(Usage);
                        return ExitUsage;
                    }
                    folder = arg;
                    break;
            }
        }

        if (folder is null)
        {
            stderr.Write(Usage);
            return ExitUsage;
        }

        try
        {
            var run = ProbeEngine.Run(folder, hash, now ?? DateTimeOffset.UtcNow);
            stdout.Write(json ? FormatJson(run.Report) : FormatText(run));
            return run.Report.ExitCode;
        }
        catch (ProbeUsageException e)
        {
            stderr.WriteLine(e.Message);
            return ExitUsage;
        }
    }

    public static string FormatJson(ProbeReport report)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        return JsonSerializer.Serialize(report, options) + Environment.NewLine;
    }

    public static string FormatText(ProbeRun run)
    {
        var r = run.Report;
        var sb = new StringBuilder();
        sb.AppendLine("Kariera portal probe: checks the adapters against pages you saved. Nothing was fetched; no network calls.");
        sb.AppendLine($"Files: {r.FilesScanned}  portal pages: {r.PageFiles}  unknown names: {r.UnknownNames}  unreadable: {r.UnreadableFiles}");
        sb.AppendLine();

        var cols = ProbeFields.All;
        sb.Append("portal".PadRight(13)).Append("pages".PadLeft(6)).Append("offers".PadLeft(8)).Append("zero".PadLeft(6));
        foreach (var c in cols) sb.Append(c.PadLeft(13));
        sb.AppendLine("  verdict");
        foreach (var p in r.Portals)
        {
            sb.Append(p.PortalId.PadRight(13)).Append(p.Pages.ToString().PadLeft(6)).Append(p.Offers.ToString().PadLeft(8))
              .Append(p.ZeroOfferPages.ToString().PadLeft(6));
            foreach (var c in cols) sb.Append($"{Math.Round(p.Fields[c].Rate * 100):0}%".PadLeft(13));
            sb.AppendLine($"  {p.Verdict}");
        }

        if (r.NotTested.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Not tested (no saved page for these portals): {string.Join(", ", r.NotTested)}");
        }

        var reasons = r.Portals.Where(p => p.Reasons.Count > 0).ToList();
        if (reasons.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Reasons:");
            foreach (var p in reasons)
                foreach (var reason in p.Reasons)
                    sb.AppendLine($"  {p.PortalId}: {reason}");
        }

        if (run.Notes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Notes (file names are yours; they are shown here only and are not in --json):");
            foreach (var note in run.Notes) sb.AppendLine($"  {note}");
        }

        sb.AppendLine();
        sb.AppendLine(r.ExitCode == ExitPass
            ? "Result: PASS (exit 0)"
            : "Result: FAIL (exit 1). Send the table and the reasons back, see docs/PORTAL-VALIDATION.md.");
        return sb.ToString();
    }
}
