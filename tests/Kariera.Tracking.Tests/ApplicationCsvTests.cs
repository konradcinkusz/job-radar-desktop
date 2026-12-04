using System.Text;
using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Tracking.Tests;

public class ApplicationCsvTests
{
    private static readonly string Header = string.Join(';',
        TrackingTexts.Text("csv.id"), TrackingTexts.Text("csv.title"), TrackingTexts.Text("csv.company"), TrackingTexts.Text("csv.status"),
        TrackingTexts.Text("csv.appliedOn"), TrackingTexts.Text("csv.interviewOn"), TrackingTexts.Text("csv.followUpOn"), TrackingTexts.Text("csv.note"));

    private static TrackedApplication Tracked(string id, string title, string? company, ApplicationStatus status, string? note = null) =>
        new(new JobApplication(id, "offer-" + id, new DateOnly(2026, 12, 4), status, note, new DateOnly(2026, 12, 11)),
            title, company, new DateOnly(2026, 12, 10), []);

    private static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

    [Fact]
    public void Export_starts_with_a_byte_order_mark_and_uses_the_polish_headers()
    {
        var bytes = ApplicationCsv.Export([Tracked("a", Synthetic.Text("offer.title"), Synthetic.Text("offer.company"), ApplicationStatus.Sent)]);

        bytes.Take(3).ToArray().ShouldBe(new byte[] { 0xEF, 0xBB, 0xBF });
        var lines = Decode(bytes).Split("\r\n");
        lines[0].ShouldBe(Header);
        lines[1].ShouldBe(string.Join(';', "a", Synthetic.Text("offer.title"), Synthetic.Text("offer.company"),
            TrackingTexts.Text("status.sent"), "2026-12-04", "2026-12-10", "2026-12-11", string.Empty));
    }

    [Fact]
    public void Empty_export_still_has_the_header()
    {
        Decode(ApplicationCsv.Export([])).ShouldBe(Header + "\r\n");
    }

    [Fact]
    public void Cells_with_separators_quotes_and_line_breaks_are_quoted()
    {
        var text = Decode(ApplicationCsv.Export([Tracked("b", "Analityst; \"senior\"", null, ApplicationStatus.Planned, "Linia1\nLinia2")]));

        text.ShouldContain("\"Analityst; \"\"senior\"\"\"");
        text.ShouldContain("\"Linia1\nLinia2\"");
    }

    [Fact]
    public void Cells_that_could_run_as_formulas_are_neutralised()
    {
        ApplicationCsv.Escape("=HYPERLINK(\"x\")").ShouldBe("\"'=HYPERLINK(\"\"x\"\")\"");
        ApplicationCsv.Escape("+48 123").ShouldBe("'+48 123");
        ApplicationCsv.Escape("@SUM").ShouldBe("'@SUM");
        ApplicationCsv.Escape("Analityk").ShouldBe("Analityk");
    }

    [Fact]
    public void Status_labels_come_from_the_resources()
    {
        ApplicationCsv.StatusLabel(ApplicationStatus.Interview).ShouldBe(TrackingTexts.Text("status.interview"));
        ApplicationCsv.StatusLabel(ApplicationStatus.Withdrawn).ShouldBe(TrackingTexts.Text("status.withdrawn"));
    }
}
