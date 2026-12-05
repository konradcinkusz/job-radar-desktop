using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kariera.Signing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kariera.Orders.Tests;

public sealed class FakeTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class RecordingMailer : ILicenseMailer
{
    public List<(string Email, string Token, DateTimeOffset Expires)> Sent { get; } = [];
    public Task SendAsync(string email, string licenseToken, DateTimeOffset expiresAt, CancellationToken ct) { Sent.Add((email, licenseToken, expiresAt)); return Task.CompletedTask; }
}

/// <summary>A provider that leaves the order pending until a webhook arrives (what a real provider does). It reuses the mock's HMAC webhook format.</summary>
public sealed class ManualProvider(OrdersOptions options) : IPaymentProvider
{
    private readonly MockPaymentProvider _hmac = new(options);
    public string Name => "manual-test";
    public Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest r, CancellationToken ct) => Task.FromResult(new CheckoutSession("ref-" + r.OrderId, "https://pay.example.test/" + r.OrderId, false));
    public WebhookResult VerifyAndParseWebhook(string rawBody, IReadOnlyDictionary<string, string> headers) => _hmac.VerifyAndParseWebhook(rawBody, headers);
}

public sealed class OrdersApp : IDisposable
{
    public const string Secret = "synthetic-webhook-secret-0001";
    public const string Email = "jan.kowalski@example.com";
    public (string PrivateSeed, string PublicKey) Keys { get; } = LicenseKeys.Generate();
    public FakeTime Time { get; } = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
    public RecordingMailer Mailer { get; } = new();
    public string Dir { get; } = Directory.CreateTempSubdirectory().FullName;
    public string DbPath => Path.Combine(Dir, "orders.db");
    public WebApplicationFactory<Program> Factory { get; }
    public byte[] PublicKeyBytes => Convert.FromBase64String(Keys.PublicKey);

    public OrdersApp(bool manualPayment = false, Dictionary<string, string?>? settings = null)
    {
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) =>
            {
                var d = new Dictionary<string, string?>
                {
                    ["DB_PATH"] = DbPath, ["LICENSE_SIGNING_KEY"] = Keys.PrivateSeed, ["PAYMENT_WEBHOOK_SECRET"] = Secret,
                    ["EMAIL_HASH_PEPPER"] = "synthetic-pepper-0123456789", ["PAYMENT_PROVIDER"] = "mock",
                };
                foreach (var kv in settings ?? []) d[kv.Key] = kv.Value;
                c.AddInMemoryCollection(d);
            });
            b.ConfigureServices(s =>
            {
                s.AddSingleton<TimeProvider>(Time);
                s.AddSingleton<ILicenseMailer>(Mailer);
                if (manualPayment) s.AddSingleton<IPaymentProvider>(sp => new ManualProvider(sp.GetRequiredService<OrdersOptions>()));
            });
        });
    }

    public HttpClient Client() => Factory.CreateClient();

    public async Task<JsonElement> CreateOrder(string email = Email, string product = "kariera-annual")
    {
        var res = await Client().PostAsJsonAsync("/v1/orders", new { email, product });
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    public Task<HttpResponseMessage> Webhook(string orderId, string status = "paid", long amount = 5000, string? secret = Secret, string? signatureOverride = null)
    {
        var body = JsonSerializer.Serialize(new { orderId, status, amountGrosze = amount, providerRef = "ref-1" });
        return WebhookRaw(body, signatureOverride ?? (secret is null ? null : HmacSignature.Compute(secret, body)));
    }

    public Task<HttpResponseMessage> WebhookRaw(string body, string? signature)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/v1/payments/webhook") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (signature is not null) req.Headers.Add(MockPaymentProvider.SignatureHeader, signature);
        return Client().SendAsync(req);
    }

    public void Dispose() { Factory.Dispose(); try { Directory.Delete(Dir, true); } catch (IOException) { } }
}
