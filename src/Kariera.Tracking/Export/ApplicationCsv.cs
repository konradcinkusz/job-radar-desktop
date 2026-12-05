using System.Globalization;
using System.Text;
using Kariera.Core.Domain;

namespace Kariera.Tracking;

/// <summary>
/// CSV export of applications for the user's own spreadsheet. UTF-8 with a byte-order mark so Polish letters open correctly,
/// semicolon separated (the Polish spreadsheet default), CRLF rows, Polish headers from the resources.
/// Cells that a spreadsheet could run as a formula are prefixed with an apostrophe.
/// </summary>
public static class ApplicationCsv
{
    public const char Separator = ';';

    public static byte[] Export(IEnumerable<TrackedApplication> applications)
    {
        ArgumentNullException.ThrowIfNull(applications);
        var text = new StringBuilder();
        AppendRow(text,
        [
            TrackingTexts.Text("csv.id"),
            TrackingTexts.Text("csv.title"),
            TrackingTexts.Text("csv.company"),
            TrackingTexts.Text("csv.status"),
            TrackingTexts.Text("csv.appliedOn"),
            TrackingTexts.Text("csv.interviewOn"),
            TrackingTexts.Text("csv.followUpOn"),
            TrackingTexts.Text("csv.note"),
        ]);
        foreach (var tracked in applications)
        {
            AppendRow(text, Row(tracked));
        }

        var body = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text.ToString());
        return [.. new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble(), .. body];
    }

    /// <summary>The Polish label of a status, from the resources.</summary>
    public static string StatusLabel(ApplicationStatus status) => status switch
    {
        ApplicationStatus.Planned => TrackingTexts.Text("status.planned"),
        ApplicationStatus.Sent => TrackingTexts.Text("status.sent"),
        ApplicationStatus.Interview => TrackingTexts.Text("status.interview"),
        ApplicationStatus.Offer => TrackingTexts.Text("status.offer"),
        ApplicationStatus.Rejected => TrackingTexts.Text("status.rejected"),
        ApplicationStatus.Withdrawn => TrackingTexts.Text("status.withdrawn"),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static string[] Row(TrackedApplication tracked)
    {
        var application = tracked.Application;
        return
        [
            application.Id,
            tracked.Title,
            tracked.Company ?? string.Empty,
            StatusLabel(application.Status),
            Date(application.AppliedOn),
            tracked.InterviewOn is { } interview ? Date(interview) : string.Empty,
            application.RemindOn is { } followUp ? Date(followUp) : string.Empty,
            application.Note ?? string.Empty,
        ];
    }

    private static string Date(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void AppendRow(StringBuilder text, IReadOnlyList<string> cells)
    {
        text.Append(string.Join(Separator, cells.Select(Escape)));
        text.Append("\r\n");
    }

    /// <summary>Quotes a cell when needed and neutralises a leading formula character.</summary>
    internal static string Escape(string value)
    {
        var cell = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        if (cell.IndexOfAny([Separator, '"', '\r', '\n']) < 0)
        {
            return cell;
        }

        return "\"" + cell.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
