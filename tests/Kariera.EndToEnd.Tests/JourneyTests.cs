using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using Kariera.Documents.Testing;

namespace Kariera.EndToEnd.Tests;

/// <summary>The whole product over HTTP with the host token: wizard, CV, facts, directions, offer, scoring, documents, application, interview preparation, export, wipe.</summary>
public sealed class JourneyTests
{
    private static readonly string[] Pii = ["44051401359", "anna.testowa@example.com", "601 234 567", "601234567", "+48601", "example.com/anna-testowa"];
    // Names are matched as whole words: a surrogate first name such as "Hanna" legitimately contains "anna".
    private static readonly System.Text.RegularExpressions.Regex Name = new(@"\b(Anna|Testowa)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    [Fact]
    public async Task A_person_goes_from_licence_key_to_tailored_documents_and_wipes_everything()
    {
        using var app = new JourneyApp();
        var api = app.Api();

        // --- wizard: licence, consent --------------------------------------------------------------------------------
        (await api.GetJson("/api/onboarding")).GetProperty("nextStep").GetString().ShouldBe("license");
        var rejected = await api.PostAsJsonAsync("/api/license/activate", new { key = "NOT-A-KEY" });
        (await rejected.Json(HttpStatusCode.BadRequest)).GetProperty("code").GetString().ShouldBe("license_invalid");
        (await api.GetJson("/api/license")).GetProperty("activated").GetBoolean().ShouldBeFalse();

        var license = await api.PostJson("/api/license/activate", new { key = JourneyApp.LicenseKey });
        license.GetProperty("activated").GetBoolean().ShouldBeTrue();
        var included = license.GetProperty("credits").GetProperty("includedGrosze").GetInt64();
        included.ShouldBeGreaterThan(0);
        license.GetProperty("credits").GetProperty("remainingGrosze").GetInt64().ShouldBe(included);
        (await api.GetJson("/api/onboarding")).GetProperty("nextStep").GetString().ShouldBe("consent");

        // Without consent no AI endpoint runs and nothing reaches the upstream.
        var noConsent = await api.PostAsJsonAsync("/api/cv/import", new { name = "cv.txt", text = "x" });
        (await noConsent.Json(HttpStatusCode.Forbidden)).GetProperty("code").GetString().ShouldBe("consent_required");
        app.Upstream.Bodies.ShouldBeEmpty();
        await api.PutJson("/api/consent", new { aiProcessing = true });

        // --- short interview ("I have a CV"): choices as option ids, text as text ------------------------------------
        var state = await api.PostJson("/api/interview/start", new { fromScratch = false });
        state.GetProperty("started").GetBoolean().ShouldBeTrue();
        var guard = 0;
        while (!state.GetProperty("completed").GetBoolean() && guard++ < 40)
        {
            var q = state.GetProperty("next");
            var id = q.GetProperty("id").GetString()!;
            var kind = q.GetProperty("kind").GetString();
            object answer = id switch
            {
                "goal.occupations" => new { questionId = id, text = "kasjer, magazynier" },
                "goal.region" => new { questionId = id, text = q.GetProperty("options").EnumerateArray().First(o => o.GetProperty("id").GetString() != "all").GetProperty("id").GetString() },
                "goal.city" => new { questionId = id, text = "Łódź" },
                "expectations.min_pay" => new { questionId = id, text = "4000" },
                _ when kind is "choice" or "multi" => new { questionId = id, text = q.GetProperty("options").EnumerateArray().First().GetProperty("id").GetString() },
                _ => new { questionId = id, text = (string?)null, skip = true },
            };
            state = await api.PostJson("/api/interview/answer", answer);
        }
        state.GetProperty("completed").GetBoolean().ShouldBeTrue();
        var criteria = await api.GetJson("/api/settings/criteria");
        criteria.GetProperty("keywords").EnumerateArray().Select(k => k.GetString()).ShouldContain("kasjer");
        criteria.GetProperty("city").GetString().ShouldBe("Łódź");
        criteria.GetProperty("minMonthlyGross").GetDecimal().ShouldBe(4000);
        (await api.GetJson("/api/onboarding")).GetProperty("nextStep").GetString().ShouldBe("contact");

        // --- contact details: validated, saved encrypted, they head the documents and are masked in every model call ---------------
        (await api.PutAsJsonAsync("/api/profile/contact", new { fullName = "Anna", email = "x" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var contact = await api.PutJson("/api/profile/contact", new { fullName = "Anna Testowa", email = "anna.testowa@example.com", phone = "+48 601 234 567", city = "Łódź", links = new[] { "https://example.com/anna-testowa" } });
        contact.GetProperty("saved").GetBoolean().ShouldBeTrue();
        (await api.GetJson("/api/profile/contact")).GetProperty("email").GetString().ShouldBe("anna.testowa@example.com");
        (await api.GetJson("/api/onboarding")).GetProperty("nextStep").GetString().ShouldBe("cv");

        // --- CV: paste, extract, quote check, approve -------------------------------------------------------------------
        var creditsBefore = (await api.GetJson("/api/license")).GetProperty("credits").GetProperty("remainingGrosze").GetInt64();
        var cv = JourneyApp.Fixture("synthetic-cv.txt");
        var imported = await api.PostJson("/api/cv/import", new { name = "cv.txt", text = cv });
        imported.GetProperty("proposedFacts").GetInt32().ShouldBe(5); // the sixth fact had a quote that is not in the CV
        var proposed = (await api.GetJson("/api/facts?status=proposed")).EnumerateArray().ToList();
        proposed.Count.ShouldBe(5);
        proposed.ShouldAllBe(f => cv.Contains(f.GetProperty("quote").GetString()!));
        proposed.Select(f => f.GetProperty("text").GetString()).ShouldNotContain("Prawo jazdy kategorii B");
        (await api.GetJson("/api/license")).GetProperty("credits").GetProperty("remainingGrosze").GetInt64().ShouldBeLessThan(creditsBefore);
        (await api.GetJson("/api/onboarding")).GetProperty("nextStep").GetString().ShouldBe("facts");

        foreach (var f in proposed) await api.PostJson($"/api/facts/{f.GetProperty("id").GetString()}/approve");
        (await api.GetJson("/api/onboarding")).GetProperty("complete").GetBoolean().ShouldBeTrue();
        (await api.GetJson("/api/cv/sources")).GetArrayLength().ShouldBe(1);

        // --- directions: from facts, every direction cites evidence ----------------------------------------------------
        var directions = (await api.PostJson("/api/directions/refresh")).EnumerateArray().ToList();
        directions.ShouldNotBeEmpty();
        foreach (var d in directions)
        {
            d.GetProperty("evidence").GetArrayLength().ShouldBeGreaterThan(0);
            d.GetProperty("demandSource").GetString().ShouldNotBeNullOrEmpty();
        }
        directions.Any(d => d.TryGetProperty("explanation", out var e) && e.ValueKind == JsonValueKind.String).ShouldBeTrue("a refresh carries the model wording");

        // --- offer: paste, score by code against facts, evidence and gap -------------------------------------------------
        var offer = await api.PostJson("/api/offers/import", new { text = JourneyApp.Fixture("offer-cashier.txt") });
        var offerId = offer.GetProperty("summary").GetProperty("id").GetString()!;
        offer.GetProperty("summary").GetProperty("title").GetString()!.ShouldContain("Kasjer");
        offer.GetProperty("summary").GetProperty("score").GetInt32().ShouldBe(50); // one of two requirements is met
        var requirements = offer.GetProperty("requirements").EnumerateArray().ToList();
        var met = requirements.Single(r => r.GetProperty("state").GetString() == "met");
        met.GetProperty("factId").GetString().ShouldNotBeNullOrEmpty();
        cv.ShouldContain(met.GetProperty("quote").GetString()!);
        var missing = requirements.Single(r => r.GetProperty("state").GetString() == "missing");
        missing.GetProperty("gap").GetString().ShouldNotBeNullOrEmpty();
        missing.GetProperty("factId").ValueKind.ShouldBe(JsonValueKind.Null);
        (await api.GetJson("/api/offers?view=all")).GetArrayLength().ShouldBe(1);
        (await api.GetJson($"/api/offers/{offerId}")).GetProperty("requirements").GetArrayLength().ShouldBe(2);

        // --- documents for the offer ---------------------------------------------------------------------------------------
        var templates = (await api.GetJson("/api/documents/templates")).EnumerateArray().Select(t => t.GetProperty("id").GetString()).ToList();
        templates.Count.ShouldBeGreaterThanOrEqualTo(3);
        var cvDoc = await api.PostJson("/api/documents", new { kind = "cv", templateId = templates[0], offerId });
        var cvId = cvDoc.GetProperty("summary").GetProperty("id").GetString()!;
        var cvFactIds = cvDoc.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("items").EnumerateArray()).Select(i => i.GetProperty("factId").GetString()).ToList();
        cvFactIds.ShouldNotBeEmpty();
        var approvedIds = (await api.GetJson("/api/facts?status=approved")).EnumerateArray().Select(f => f.GetProperty("id").GetString()).ToHashSet();
        cvFactIds.ShouldAllBe(id => approvedIds.Contains(id));
        var pending = cvDoc.GetProperty("pendingChanges").EnumerateArray().ToList();
        pending.ShouldNotBeEmpty();
        foreach (var change in pending.ToList())
            cvDoc = await api.PostJson($"/api/documents/{cvId}/changes/{change.GetProperty("id").GetString()}/approve");
        cvDoc.GetProperty("pendingChanges").GetArrayLength().ShouldBe(0);
        cvDoc.GetProperty("summary").GetProperty("version").GetInt32().ShouldBeGreaterThan(1);
        cvDoc.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("section").GetString()).ShouldContain("summary");

        var docx = await api.GetAsync($"/api/documents/{cvId}/download?format=docx");
        docx.StatusCode.ShouldBe(HttpStatusCode.OK);
        var docxBytes = await docx.Content.ReadAsByteArrayAsync();
        AssertDocx(docxBytes, "Kasjer");
        AssertDocx(docxBytes, "Anna Testowa"); // the header comes from the contact profile, inserted locally
        AssertDocx(docxBytes, "anna.testowa@example.com");
        AssertDocx(docxBytes, "+48 601 234 567");
        var pdf = await api.GetAsync($"/api/documents/{cvId}/download?format=pdf");
        Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync()).Take(FakePdfRenderer.Marker.Length).ToArray()).ShouldBe(FakePdfRenderer.Marker);
        app.Pdf.Rendered.Count.ShouldBe(1);

        var letter = await api.PostJson("/api/documents", new { kind = "coverLetter", templateId = templates[0], offerId });
        var letterId = letter.GetProperty("summary").GetProperty("id").GetString()!;
        letter.GetProperty("sections")[0].GetProperty("items")[0].GetProperty("text").GetString()!.ShouldContain("kasjer");
        AssertDocx(await (await api.GetAsync($"/api/documents/{letterId}/download?format=docx")).Content.ReadAsByteArrayAsync(), "kasjer");
        (await api.GetAsync($"/api/documents/{letterId}/download?format=pdf")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await api.GetJson("/api/documents")).GetArrayLength().ShouldBe(2);

        // --- application, reminder, interview preparation -------------------------------------------------------------------
        var application = await api.PostJson("/api/applications", new { offerId, status = "sent", note = "Wysłane mailem" });
        application.GetProperty("status").GetString().ShouldBe("sent");
        application.GetProperty("remindOn").ValueKind.ShouldBe(JsonValueKind.String);
        (await api.GetJson("/api/applications")).GetArrayLength().ShouldBe(1);

        var prep = await api.GetJson($"/api/prep/{offerId}");
        var questions = prep.GetProperty("questions").EnumerateArray().ToList();
        questions.Count.ShouldBe(2);
        questions[0].GetProperty("suggestedAnswer").GetString().ShouldNotBeNullOrEmpty();
        cv.ShouldContain(questions[0].GetProperty("quote").GetString()!);
        questions[1].GetProperty("suggestedAnswer").ValueKind.ShouldBe(JsonValueKind.Null); // no fact, so no invented answer
        prep.GetProperty("coverage").GetProperty("requirementsTotal").GetInt32().ShouldBe(2);
        prep.GetProperty("coverage").GetProperty("covered").GetInt32().ShouldBe(1);
        var saved = await api.PutJson($"/api/prep/{offerId}/answers/{questions[1].GetProperty("id").GetString()}", new { answer = "Nie mam prawa jazdy, ale mogę dojeżdżać komunikacją." });
        saved.GetProperty("questions")[1].GetProperty("userAnswer").GetString()!.ShouldContain("komunikacją");

        // --- credits fell and nothing personal ever left the computer ---------------------------------------------------------
        var creditsAfter = (await api.GetJson("/api/license")).GetProperty("credits").GetProperty("remainingGrosze").GetInt64();
        creditsAfter.ShouldBeLessThan(creditsBefore);
        app.Upstream.Bodies.Count.ShouldBe(8); // facts, 2x directions, score, tailor, letter, questions, answers
        app.Upstream.Bodies.ShouldContain(b => b.Contains("CV_TEXT_BEGIN"));
        foreach (var body in app.Upstream.Bodies)
        {
            foreach (var secret in Pii) body.ShouldNotContain(secret, Case.Insensitive, "personal data reached the model provider");
            Name.IsMatch(body).ShouldBeFalse("the person's name reached the model provider");
        }

        // --- encrypted at rest, export, wipe, import ------------------------------------------------------------------------------
        AssertNothingReadable(app.DataDir, "Kasjer", "Testowa", JourneyApp.LicenseKey);
        var export = await api.PostAsJsonAsync("/api/settings/export", new { passphrase = "correct horse battery" });
        export.StatusCode.ShouldBe(HttpStatusCode.OK);
        var exported = await export.Content.ReadAsByteArrayAsync();
        Encoding.UTF8.GetString(exported).ShouldNotContain("Kasjer");

        var challenge = (await api.GetJson("/api/wipe/challenge")).GetProperty("phrase").GetString()!;
        (await api.PostAsJsonAsync("/api/wipe", new { confirmation = "nope" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await api.PostAsJsonAsync("/api/wipe", new { confirmation = challenge })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.GetJson("/api/facts")).GetArrayLength().ShouldBe(0);
        (await api.GetJson("/api/offers")).GetArrayLength().ShouldBe(0);
        (await api.GetJson("/api/license")).GetProperty("activated").GetBoolean().ShouldBeFalse();
        (await api.GetJson("/api/onboarding")).GetProperty("nextStep").GetString().ShouldBe("license");
        (await api.GetJson("/api/profile/contact")).GetProperty("saved").GetBoolean().ShouldBeFalse(); // the profile went with the key
        AssertNothingReadable(app.DataDir, "Kasjer", "Testowa", JourneyApp.LicenseKey, "anna");

        var wrong = new ByteArrayContent(exported);
        wrong.Headers.Add("X-Kariera-Passphrase", "wrong");
        (await (await api.PostAsync("/api/settings/import", wrong)).Json(HttpStatusCode.BadRequest)).GetProperty("code").GetString().ShouldBe("import_invalid");
        var right = new ByteArrayContent(exported);
        right.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        right.Headers.Add("X-Kariera-Passphrase", Uri.EscapeDataString("correct horse battery"));
        (await (await api.PostAsync("/api/settings/import", right)).Json()).GetProperty("items").GetInt32().ShouldBeGreaterThan(0);
        (await api.GetJson("/api/facts?status=approved")).GetArrayLength().ShouldBe(5);
        (await api.GetJson("/api/license")).GetProperty("activated").GetBoolean().ShouldBeTrue();
        (await api.GetJson("/api/profile/contact")).GetProperty("fullName").GetString().ShouldBe("Anna Testowa"); // the profile travels with the export
    }

    [Fact]
    public async Task Without_a_token_nothing_is_served()
    {
        using var app = new JourneyApp();
        var anonymous = app.Api();
        anonymous.DefaultRequestHeaders.Remove("X-Kariera-Token");
        (await anonymous.GetAsync("/api/onboarding")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("/")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    internal static void AssertDocx(byte[] bytes, string expectedText)
    {
        using var ms = new MemoryStream(bytes);
        using var doc = WordprocessingDocument.Open(ms, false);
        doc.MainDocumentPart!.Document!.Body!.InnerText.ShouldContain(expectedText);
    }

    internal static void AssertNothingReadable(string dir, params string[] needles)
    {
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            var text = Encoding.Latin1.GetString(File.ReadAllBytes(file));
            var utf8 = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            foreach (var n in needles)
            {
                text.ShouldNotContain(n, Case.Insensitive, $"{Path.GetFileName(file)} holds readable data");
                utf8.ShouldNotContain(n, Case.Insensitive, $"{Path.GetFileName(file)} holds readable data");
            }
        }
    }
}
