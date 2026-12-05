using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kariera.Signing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Kariera.Orders.Tests;

public class OrderLifecycleTests
{
    [Fact]
    public async Task A_mock_order_is_paid_at_once_and_carries_a_licence_that_verifies_offline()
    {
        using var app = new OrdersApp();
        var o = await app.CreateOrder();
        o.GetProperty("status").GetString().ShouldBe("paid");
        o.GetProperty("id").GetString()!.ShouldStartWith("ord_");
        o.GetProperty("emailMasked").GetString().ShouldBe("j***@example.com");

        var lic = o.GetProperty("license");
        var r = LicenseToken.Verify(lic.GetProperty("token").GetString(), app.PublicKeyBytes, app.Time.Now);
        r.IsValid.ShouldBeTrue();
        r.Payload!.LicenseId.ShouldBe(lic.GetProperty("licenseId").GetString());
        r.Payload.IncludedGrosze.ShouldBe(2200);
        r.Payload.Plan.ShouldBe("kariera-annual");
        r.Payload.ExpiresAt.ShouldBe(app.Time.Now.AddDays(365));
        LicenseToken.Verify(lic.GetProperty("token").GetString(), app.PublicKeyBytes, app.Time.Now.AddDays(366)).Failure.ShouldBe(LicenseTokenFailure.Expired);
    }

    [Fact]
    public async Task Amounts_are_net_vat_gross_with_23_percent_and_add_up()
    {
        using var app = new OrdersApp();
        var o = await app.CreateOrder();
        o.GetProperty("grossGrosze").GetInt64().ShouldBe(5000);
        o.GetProperty("netGrosze").GetInt64().ShouldBe(4065);
        o.GetProperty("vatGrosze").GetInt64().ShouldBe(935);
        o.GetProperty("vatRatePercent").GetInt32().ShouldBe(23);
    }

    [Theory]
    [InlineData(5000, 23, 4065, 935)]
    [InlineData(12300, 23, 10000, 2300)]
    [InlineData(1, 23, 1, 0)]
    [InlineData(9999, 0, 9999, 0)]
    public void Net_plus_vat_is_always_gross(long gross, int rate, long net, long vat)
    {
        var (n, v) = Pricing.Split(gross, rate);
        n.ShouldBe(net);
        v.ShouldBe(vat);
        (n + v).ShouldBe(gross);
    }

    [Fact]
    public async Task The_status_endpoint_returns_the_same_licence_token()
    {
        using var app = new OrdersApp();
        var o = await app.CreateOrder();
        var again = await app.Client().GetFromJsonAsync<JsonElement>("/v1/orders/" + o.GetProperty("id").GetString());
        again.GetProperty("status").GetString().ShouldBe("paid");
        again.GetProperty("license").GetProperty("token").GetString().ShouldBe(o.GetProperty("license").GetProperty("token").GetString());
    }

    [Fact]
    public async Task An_unknown_order_is_404()
    {
        using var app = new OrdersApp();
        (await app.Client().GetAsync("/v1/orders/ord_nope")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("a@b")]
    [InlineData("two@example.com, other@example.com")]
    public async Task A_bad_email_is_rejected(string? email)
    {
        using var app = new OrdersApp();
        var res = await app.Client().PostAsJsonAsync("/v1/orders", new { email, product = "kariera-annual" });
        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<OrderError>())!.Code.ShouldBe("invalid_email");
    }

    [Fact]
    public async Task An_unknown_product_is_rejected()
    {
        using var app = new OrdersApp();
        var res = await app.Client().PostAsJsonAsync("/v1/orders", new { email = OrdersApp.Email, product = "free-credits" });
        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<OrderError>())!.Code.ShouldBe("unknown_product");
    }

    [Fact]
    public async Task Order_records_do_not_contain_the_email()
    {
        using var app = new OrdersApp();
        await app.CreateOrder();
        var bytes = await File.ReadAllBytesAsync(app.DbPath);
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        text.ShouldNotContain(OrdersApp.Email);
        text.ShouldNotContain("jan.kowalski");
        text.ShouldContain("j***@example.com");
    }

    [Fact]
    public async Task The_email_hash_is_keyed_so_it_is_not_a_plain_sha256()
    {
        var plain = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(OrdersApp.Email))).ToLowerInvariant();
        EmailAddress.Hash(OrdersApp.Email, "pepper-one-0123456789").ShouldNotBe(plain);
        EmailAddress.Hash(OrdersApp.Email, "pepper-one-0123456789").ShouldNotBe(EmailAddress.Hash(OrdersApp.Email, "pepper-two-0123456789"));
        EmailAddress.Hash("jan.kowalski@example.com", "p-0123456789012345").ShouldBe(EmailAddress.Hash(EmailAddress.Normalize("  Jan.Kowalski@Example.com ")!, "p-0123456789012345"));
        await Task.CompletedTask;
    }

    [Fact]
    public void Startup_fails_without_a_signing_key_and_for_an_unimplemented_provider()
    {
        var noKey = new OrdersApp(settings: new() { ["LICENSE_SIGNING_KEY"] = "" });
        Should.Throw<InvalidOperationException>(() => noKey.Client()).Message.ShouldContain("LICENSE_SIGNING_KEY");
        noKey.Dispose();
        var noPepper = new OrdersApp(settings: new() { ["EMAIL_HASH_PEPPER"] = "short" });
        Should.Throw<InvalidOperationException>(() => noPepper.Client()).Message.ShouldContain("EMAIL_HASH_PEPPER");
        noPepper.Dispose();
        var real = new OrdersApp(settings: new() { ["PAYMENT_PROVIDER"] = "someprovider" });
        Should.Throw<InvalidOperationException>(() => real.Client());
        real.Dispose();
    }

    [Fact]
    public async Task A_pending_order_shows_the_checkout_url_and_no_licence()
    {
        using var app = new OrdersApp(manualPayment: true);
        var o = await app.CreateOrder();
        o.GetProperty("status").GetString().ShouldBe("pending");
        o.GetProperty("checkoutUrl").GetString().ShouldStartWith("https://pay.example.test/");
        o.TryGetProperty("license", out var lic).ShouldBeTrue();
        lic.ValueKind.ShouldBe(JsonValueKind.Null);
    }
}

public class WebhookTests
{
    [Fact]
    public async Task A_correctly_signed_paid_notice_pays_the_order_and_issues_the_licence()
    {
        using var app = new OrdersApp(manualPayment: true);
        var id = (await app.CreateOrder()).GetProperty("id").GetString()!;
        var res = await app.Webhook(id);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("applied").GetBoolean().ShouldBeTrue();
        var o = await app.Client().GetFromJsonAsync<JsonElement>("/v1/orders/" + id);
        o.GetProperty("status").GetString().ShouldBe("paid");
        LicenseToken.Verify(o.GetProperty("license").GetProperty("token").GetString(), app.PublicKeyBytes, app.Time.Now).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("wrong-secret")]
    [InlineData(null)]
    public async Task A_wrong_or_missing_signature_is_rejected_and_nothing_is_paid(string? secret)
    {
        using var app = new OrdersApp(manualPayment: true);
        var id = (await app.CreateOrder()).GetProperty("id").GetString()!;
        var res = await app.Webhook(id, secret: secret);
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client().GetFromJsonAsync<JsonElement>("/v1/orders/" + id)).GetProperty("status").GetString().ShouldBe("pending");
    }

    [Fact]
    public async Task A_tampered_body_is_rejected()
    {
        using var app = new OrdersApp(manualPayment: true);
        var id = (await app.CreateOrder()).GetProperty("id").GetString()!;
        var body = JsonSerializer.Serialize(new { orderId = id, status = "paid", amountGrosze = 5000L });
        var res = await app.WebhookRaw(body.Replace("5000", "5001"), HmacSignature.Compute(OrdersApp.Secret, body));
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Without_a_configured_secret_every_webhook_is_rejected()
    {
        using var app = new OrdersApp(manualPayment: true, settings: new() { ["PAYMENT_WEBHOOK_SECRET"] = "" });
        var id = (await app.CreateOrder()).GetProperty("id").GetString()!;
        // Signed with an empty secret, as an attacker who guesses "no secret" would.
        var body = JsonSerializer.Serialize(new { orderId = id, status = "paid", amountGrosze = 5000L });
        (await app.WebhookRaw(body, HmacSignature.Compute("", body))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Webhook(id, secret: OrdersApp.Secret)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_signed_but_malformed_body_is_a_400()
    {
        using var app = new OrdersApp(manualPayment: true);
        const string body = "{\"orderId\":\"x\"}";
        (await app.WebhookRaw(body, HmacSignature.Compute(OrdersApp.Secret, body))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        const string bad = "not json";
        (await app.WebhookRaw(bad, HmacSignature.Compute(OrdersApp.Secret, bad))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        const string weird = "{\"orderId\":\"x\",\"status\":\"refunded\",\"amountGrosze\":1}";
        (await app.WebhookRaw(weird, HmacSignature.Compute(OrdersApp.Secret, weird))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_payment_of_the_wrong_amount_does_not_buy_a_licence()
    {
        using var app = new OrdersApp(manualPayment: true);
        var id = (await app.CreateOrder()).GetProperty("id").GetString()!;
        var res = await app.Webhook(id, amount: 100);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("applied").GetBoolean().ShouldBeFalse();
        (await app.Client().GetFromJsonAsync<JsonElement>("/v1/orders/" + id)).GetProperty("status").GetString().ShouldBe("pending");
    }

    [Fact]
    public async Task A_repeated_notice_does_not_issue_a_second_licence()
    {
        using var app = new OrdersApp(manualPayment: true);
        var id = (await app.CreateOrder()).GetProperty("id").GetString()!;
        await app.Webhook(id);
        var first = (await app.Client().GetFromJsonAsync<JsonElement>("/v1/orders/" + id)).GetProperty("license");
        app.Time.Now = app.Time.Now.AddHours(3);
        var again = await app.Webhook(id);
        (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("applied").GetBoolean().ShouldBeFalse();
        var second = (await app.Client().GetFromJsonAsync<JsonElement>("/v1/orders/" + id)).GetProperty("license");
        second.GetProperty("licenseId").GetString().ShouldBe(first.GetProperty("licenseId").GetString());
        second.GetProperty("token").GetString().ShouldBe(first.GetProperty("token").GetString());
    }

    [Fact]
    public async Task A_failure_notice_marks_pending_failed_but_never_undoes_a_payment()
    {
        using var app = new OrdersApp(manualPayment: true);
        var failed = (await app.CreateOrder()).GetProperty("id").GetString()!;
        await app.Webhook(failed, status: "failed");
        (await app.Client().GetFromJsonAsync<JsonElement>("/v1/orders/" + failed)).GetProperty("status").GetString().ShouldBe("failed");
        await app.Webhook(failed); // the provider later settles it
        (await app.Client().GetFromJsonAsync<JsonElement>("/v1/orders/" + failed)).GetProperty("status").GetString().ShouldBe("paid");

        var paid = (await app.CreateOrder()).GetProperty("id").GetString()!;
        await app.Webhook(paid);
        await app.Webhook(paid, status: "failed");
        (await app.Client().GetFromJsonAsync<JsonElement>("/v1/orders/" + paid)).GetProperty("status").GetString().ShouldBe("paid");
    }

    [Fact]
    public async Task A_notice_for_an_unknown_order_changes_nothing()
    {
        using var app = new OrdersApp(manualPayment: true);
        var res = await app.Webhook("ord_unknown");
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("applied").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public void The_hmac_check_is_constant_format_and_fails_closed()
    {
        HmacSignature.IsValid("s", "body", HmacSignature.Compute("s", "body")).ShouldBeTrue();
        HmacSignature.IsValid("s", "body", HmacSignature.Compute("s", "body").ToUpperInvariant().Replace("SHA256=", "sha256=")).ShouldBeTrue();
        HmacSignature.IsValid("s", "body", "sha256=00").ShouldBeFalse();
        HmacSignature.IsValid("s", "body", null).ShouldBeFalse();
        HmacSignature.IsValid("", "body", HmacSignature.Compute("", "body")).ShouldBeFalse();
    }
}

public class ResendTests
{
    [Fact]
    public async Task Resend_mails_the_same_token_to_the_address_given()
    {
        using var app = new OrdersApp();
        var o = await app.CreateOrder();
        var res = await app.Client().PostAsJsonAsync("/v1/licenses/resend", new { email = "  JAN.Kowalski@example.com " });
        res.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var sent = app.Mailer.Sent.ShouldHaveSingleItem();
        sent.Email.ShouldBe(OrdersApp.Email);
        sent.Token.ShouldBe(o.GetProperty("license").GetProperty("token").GetString());
    }

    [Fact]
    public async Task An_unknown_address_gets_the_same_answer_and_no_mail()
    {
        using var app = new OrdersApp();
        await app.CreateOrder();
        var res = await app.Client().PostAsJsonAsync("/v1/licenses/resend", new { email = "someone.else@example.com" });
        res.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        app.Mailer.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_pending_order_is_not_resent()
    {
        using var app = new OrdersApp(manualPayment: true);
        await app.CreateOrder();
        (await app.Client().PostAsJsonAsync("/v1/licenses/resend", new { email = OrdersApp.Email })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        app.Mailer.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task Resend_is_limited_per_address_per_hour()
    {
        using var app = new OrdersApp();
        await app.CreateOrder();
        for (var i = 0; i < 3; i++) (await app.Client().PostAsJsonAsync("/v1/licenses/resend", new { email = OrdersApp.Email })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await app.Client().PostAsJsonAsync("/v1/licenses/resend", new { email = OrdersApp.Email })).StatusCode.ShouldBe((HttpStatusCode)429);
        app.Mailer.Sent.Count.ShouldBe(3);
        app.Time.Now = app.Time.Now.AddMinutes(61);
        (await app.Client().PostAsJsonAsync("/v1/licenses/resend", new { email = OrdersApp.Email })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task A_bad_address_is_a_400()
    {
        using var app = new OrdersApp();
        (await app.Client().PostAsJsonAsync("/v1/licenses/resend", new { email = "nope" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}

public class InvoiceTests
{
    [Fact]
    public async Task A_paid_order_has_a_placeholder_invoice_clearly_marked_not_ksef()
    {
        using var app = new OrdersApp();
        var id = (await app.CreateOrder()).GetProperty("id").GetString()!;
        var res = await app.Client().GetAsync($"/v1/orders/{id}/invoice");
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        res.Content.Headers.ContentType!.MediaType.ShouldBe("text/html");
        var html = await res.Content.ReadAsStringAsync();
        html.ShouldContain("NOT a KSeF-compliant invoice — placeholder");
        html.ShouldContain("40.65 PLN");
        html.ShouldContain("9.35 PLN");
        html.ShouldContain("50.00 PLN");
        html.ShouldContain("23%");
        html.ShouldContain("j***@example.com");
        html.ShouldNotContain(OrdersApp.Email);
    }

    [Fact]
    public async Task A_pending_order_has_no_invoice()
    {
        using var app = new OrdersApp(manualPayment: true);
        var id = (await app.CreateOrder()).GetProperty("id").GetString()!;
        (await app.Client().GetAsync($"/v1/orders/{id}/invoice")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public void Values_are_html_encoded()
    {
        var m = new InvoiceModel("N<1>", new DateOnly(2026, 12, 5), "ord_\"x\"", "<script>alert(1)</script>", [new InvoiceLine("<b>x</b>", 100, 23, 23, 123)], 100, 23, 123);
        var html = InvoiceRenderer.Render(m);
        html.ShouldNotContain("<script>");
        html.ShouldNotContain("<b>x</b>");
        html.ShouldContain("&lt;script&gt;");
        html.ShouldContain(InvoiceModel.Notice);
    }
}

public class HealthTests
{
    [Fact]
    public async Task Health_is_ok() { using var app = new OrdersApp(); (await app.Client().GetAsync("/health")).StatusCode.ShouldBe(HttpStatusCode.OK); }
}
