using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Kariera.EndToEnd.Tests;

/// <summary>The user's contact profile over the real proxy and host: masked in every upstream body, used only locally for the header, gone after the wipe.</summary>
public sealed class ContactTests
{
    // Synthetic person, deliberately different from the one on the first line of the fixture CV ("Anna Testowa").
    private static readonly object Profile = new
    {
        fullName = "Zofia Przykładowska", email = "zofia.przykladowska@example.com", phone = "602 111 222", city = "Gdynia", links = new[] { "https://example.com/zofia-przykladowska" },
    };
    private static readonly string[] Values = ["Zofia", "Przykładowska", "zofia.przykladowska@example.com", "602 111 222", "602111222", "Gdynia", "example.com/zofia-przykladowska"];

    private static async Task<HttpClient> ReadyAsync(JourneyApp app)
    {
        var api = app.Api();
        await api.PostJson("/api/license/activate", new { key = JourneyApp.LicenseKey });
        await api.PutJson("/api/consent", new { aiProcessing = true });
        return api;
    }

    // The fixture CV with the contact line the person would write; the offer asks for a cash register, in the city the person lives in.
    private static string CvWithContact() => JourneyApp.Fixture("synthetic-cv.txt")
        + "\nKontakt: Zofia Przykładowska, zofia.przykladowska@example.com, 602 111 222, Gdynia, https://example.com/zofia-przykladowska\n";

    private static async Task ApproveAllAsync(HttpClient api)
    {
        foreach (var f in (await api.GetJson("/api/facts?status=proposed")).EnumerateArray())
            await api.PostJson($"/api/facts/{f.GetProperty("id").GetString()}/approve");
    }

    [Fact]
    public async Task Contact_values_never_reach_the_model_provider_in_any_step_and_head_the_documents_locally()
    {
        using var app = new JourneyApp();
        var api = await ReadyAsync(app);
        await api.PutJson("/api/profile/contact", Profile);

        await api.PostJson("/api/cv/import", new { name = "cv.txt", text = CvWithContact() });
        await ApproveAllAsync(api);
        await api.PostJson("/api/directions/refresh");
        var offer = await api.PostJson("/api/offers/import", new { text = JourneyApp.Fixture("offer-cashier.txt") + "\nKontakt: Zofia Przykładowska, zofia.przykladowska@example.com, Gdynia\n" });
        var offerId = offer.GetProperty("summary").GetProperty("id").GetString()!;
        var cv = await api.PostJson("/api/documents", new { kind = "cv", templateId = "classic", offerId });
        await api.PostJson("/api/documents", new { kind = "coverLetter", templateId = "classic", offerId });
        await api.GetJson($"/api/prep/{offerId}");

        app.Upstream.Bodies.Count.ShouldBeGreaterThanOrEqualTo(6);
        app.Upstream.Bodies.ShouldContain(b => b.Contains("CV_TEXT_BEGIN"));
        foreach (var body in app.Upstream.Bodies)
            foreach (var v in Values) body.ShouldNotContain(v, Case.Insensitive, $"contact value '{v}' reached the model provider");

        // The header is inserted locally from the profile (PDF path renders the HTML header).
        var cvId = cv.GetProperty("summary").GetProperty("id").GetString()!;
        (await api.GetAsync($"/api/documents/{cvId}/download?format=pdf")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = app.Pdf.Rendered.Last();
        foreach (var shown in new[] { "<h1>Zofia Przykładowska</h1>", "zofia.przykladowska@example.com", "602 111 222", "Gdynia", "https://example.com/zofia-przykladowska" }) html.ShouldContain(shown);
        JourneyTests.AssertDocx(await (await api.GetAsync($"/api/documents/{cvId}/download?format=docx")).Content.ReadAsByteArrayAsync(), "zofia.przykladowska@example.com");
    }

    [Fact]
    public async Task A_saved_profile_replaces_the_first_line_guess()
    {
        using var app = new JourneyApp();
        var api = await ReadyAsync(app);
        await api.PutJson("/api/profile/contact", Profile);
        await api.PostJson("/api/cv/import", new { name = "cv.txt", text = JourneyApp.Fixture("synthetic-cv.txt") });

        // No guess was stored, and the header does not come from the first line of the CV.
        var store = app.Services.GetRequiredService<Kariera.Core.Abstractions.IKarieraStore>();
        (await store.GetAsync<Kariera.Host.Services.ContactProfile>(HostCollectionsName, "contact.guess")).ShouldBeNull();
        (await api.GetJson("/api/profile/contact")).GetProperty("fullName").GetString().ShouldBe("Zofia Przykładowska");
    }

    [Fact]
    public async Task Without_a_profile_the_first_line_guess_is_only_a_fallback_for_masking()
    {
        using var app = new JourneyApp();
        var api = await ReadyAsync(app);
        (await api.GetJson("/api/profile/contact")).GetProperty("saved").GetBoolean().ShouldBeFalse();
        await api.PostJson("/api/cv/import", new { name = "cv.txt", text = JourneyApp.Fixture("synthetic-cv.txt") });

        // The surname of the first line is still masked ...
        foreach (var body in app.Upstream.Bodies) body.ShouldNotContain("Testowa", Case.Insensitive);
        // ... but it is not presented as the user's own contact profile.
        (await api.GetJson("/api/profile/contact")).GetProperty("saved").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Skipping_the_step_moves_the_wizard_on_and_a_later_save_replaces_the_skip()
    {
        using var app = new JourneyApp();
        var api = await ReadyAsync(app);
        await api.PostJson("/api/interview/start", new { fromScratch = true });
        var state = await api.GetJson("/api/profile/contact");
        (state.GetProperty("saved").GetBoolean(), state.GetProperty("skipped").GetBoolean()).ShouldBe((false, false));
        state = await api.PostJson("/api/profile/contact/skip");
        state.GetProperty("skipped").GetBoolean().ShouldBeTrue();
        (await api.GetJson("/api/onboarding")).GetProperty("contactDecided").GetBoolean().ShouldBeTrue();
        state = await api.PutJson("/api/profile/contact", Profile);
        (state.GetProperty("saved").GetBoolean(), state.GetProperty("skipped").GetBoolean()).ShouldBe((true, false));
    }

    [Theory]
    [InlineData("Zofia", "zofia@example.com", "602 111 222", "contact_name_invalid")]
    [InlineData("Zofia Przykładowska", "zofia-at-example.com", "602 111 222", "contact_email_invalid")]
    [InlineData("Zofia Przykładowska", "zofia@example.com", "12", "contact_phone_invalid")]
    public async Task Invalid_input_is_a_400_with_a_stable_code_and_nothing_is_stored(string name, string email, string phone, string code)
    {
        using var app = new JourneyApp();
        var api = app.Api();
        var response = await api.PutAsJsonAsync("/api/profile/contact", new { fullName = name, email, phone });
        (await response.Json(HttpStatusCode.BadRequest)).GetProperty("code").GetString().ShouldBe(code);
        (await api.GetJson("/api/profile/contact")).GetProperty("saved").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task The_profile_is_encrypted_at_rest_and_the_wipe_removes_it()
    {
        using var app = new JourneyApp();
        var api = app.Api();
        await api.PutJson("/api/profile/contact", Profile);
        JourneyTests.AssertNothingReadable(app.DataDir, "Przykładowska", "zofia.przykladowska", "602 111 222", "Gdynia");

        var challenge = (await api.GetJson("/api/wipe/challenge")).GetProperty("phrase").GetString()!;
        (await api.PostAsJsonAsync("/api/wipe", new { confirmation = challenge })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var after = await api.GetJson("/api/profile/contact");
        after.GetProperty("saved").GetBoolean().ShouldBeFalse();
        after.GetProperty("fullName").GetString().ShouldBe("");
        (await api.GetJson("/api/onboarding")).GetProperty("contactDecided").GetBoolean().ShouldBeFalse();
    }

    private const string HostCollectionsName = "host.settings";
}
