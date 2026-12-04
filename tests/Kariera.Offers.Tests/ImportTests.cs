using Kariera.Core.Domain;
using Kariera.Offers.Import;
using Shouldly;
using Xunit;

namespace Kariera.Offers.Tests;

public class ImportTests
{
    private readonly OfferImporter _importer = new(Fx.Clock);

    [Fact]
    public void Pasted_text_is_read_from_labelled_lines()
    {
        var text = Fx.Load<TradeCase[]>("trades.json").First(c => c.Name == "welder").Offer;
        var offer = _importer.FromPastedText(text);

        offer.Origin.ShouldBe(OfferOrigin.UserPasted);
        offer.Title.ShouldBe(text.Split('\n')[0]);
        offer.Company.ShouldNotBeNull().ShouldStartWith("Metalbud");
        offer.Location.ShouldNotBeNull().ShouldBe(text.Split('\n').First(l => l.StartsWith("Lokalizacja:", StringComparison.Ordinal))[13..]);
        offer.Salary.ShouldNotBeNull().ShouldContain("6 500");
        offer.Description.ShouldBe(text.Trim());
        offer.FirstSeen.ShouldBe(Fx.Now);
        offer.Status.ShouldBe(OfferStatus.New);
        offer.Id.ShouldBe(Identity.OfferIdentity.KeyOf(offer));
    }

    [Fact]
    public void Pasted_text_without_labels_falls_back_to_first_line_and_salary_pattern()
    {
        var offer = _importer.FromPastedText("Warehouse operator\nWe pay 4 800 PLN gross per month. Apply at https://x.example/job/5.");
        offer.Title.ShouldBe("Warehouse operator");
        offer.Company.ShouldBeNull();
        offer.Salary.ShouldNotBeNull().ShouldContain("4 800");
        offer.Url.ShouldBe("https://x.example/job/5");
    }

    [Fact]
    public void Link_text_keeps_the_url_and_marks_origin_without_fetching_anything()
    {
        var offer = _importer.FromLinkText("https://www.portal.example/o/77", "Cook\nHotel kitchen job");
        offer.Origin.ShouldBe(OfferOrigin.UserUrl);
        offer.Url.ShouldBe("https://www.portal.example/o/77");
        offer.Source.ShouldBe("www.portal.example");
    }

    [Fact]
    public void Html_alert_email_yields_one_offer_per_job_link_without_noise_or_duplicates()
    {
        var offers = _importer.FromEml(Fx.Bytes("alert_html.eml"));

        offers.Count.ShouldBe(2);
        offers.ShouldAllBe(o => o.Origin == OfferOrigin.EmailAlert);
        var welder = offers[0];
        welder.Url.ShouldBe("https://jobs.example/o/123?utm_source=mail");
        welder.Title.ShouldStartWith("Spawacz");
        welder.Company.ShouldNotBeNull().ShouldStartWith("Metalbud");
        welder.Location.ShouldNotBeNull().ShouldStartWith("Gda");
        welder.Description.ShouldContain("6 500");
        welder.Salary.ShouldNotBeNull();
        welder.Source.ShouldBe("email:jobs.example");
        welder.PostedAt.ShouldBe(new DateTimeOffset(2026, 11, 30, 7, 0, 0, TimeSpan.FromHours(1)));
        offers.ShouldNotContain(o => o.Url!.Contains("unsubscribe", StringComparison.Ordinal));
    }

    [Fact]
    public void Plain_alert_email_in_a_legacy_charset_is_decoded_and_split_by_link()
    {
        var offers = _importer.FromEml(Fx.Bytes("alert_plain.eml"));

        offers.Select(o => o.Url).ShouldBe(["https://jobs.example/o/789", "https://jobs.example/o/790"]);
        offers[0].Title.ShouldStartWith("Kucharz");
        offers[0].Location.ShouldNotBeNull().ShouldStartWith("Zakopane");
        offers[0].Salary.ShouldNotBeNull().ShouldContain("28");
        offers[1].Description.ShouldContain("Wroc");
        offers.ShouldNotContain(o => o.Url!.Contains("unsubscribe", StringComparison.Ordinal));
    }

    [Fact]
    public void Mbox_is_split_into_messages_and_deduplicated_across_them()
    {
        var offers = _importer.FromMbox(Fx.Bytes("alerts.mbox"));

        // 123 (html), 456, 789, 790; the third message repeats 123 with other tracking parameters.
        offers.Count.ShouldBe(4);
        offers.Count(o => o.Url!.Contains("/o/123", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public void Subject_with_encoded_words_and_base64_bodies_are_decoded()
    {
        var messages = MimeParser.ParseMbox(Fx.Bytes("alerts.mbox"));
        messages.Count.ShouldBe(3);
        messages[0].Subject.ShouldBe("Nowe oferty: spawacz, magazynier");
        messages[2].PlainText.ShouldContain("Spawacz MIG/MAG");
    }

    [Fact]
    public void Message_without_links_yields_no_offers()
    {
        var eml = "From: a@b.example\nSubject: hi\nContent-Type: text/plain\n\nNo links here at all.\n";
        _importer.FromEml(eml).ShouldBeEmpty();
    }

    [Fact]
    public void Attachments_are_ignored_and_html_text_is_extracted()
    {
        var eml = "From: a@b.example\nSubject: x\nContent-Type: multipart/mixed; boundary=\"B\"\n\n--B\nContent-Type: text/html; charset=utf-8\n\n<p>Hi</p><a href=\"https://j.example/1\">Baker - Bakery - Lublin</a> fresh bread\n--B\nContent-Type: text/plain\nContent-Disposition: attachment; filename=\"x.txt\"\n\nhttps://secret.example/attached\n--B--\n";
        var offers = _importer.FromEml(eml);
        offers.Count.ShouldBe(1);
        offers[0].Title.ShouldBe("Baker");
        offers[0].Company.ShouldBe("Bakery");
    }
}
