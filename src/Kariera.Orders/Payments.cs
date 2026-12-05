using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kariera.Orders;

/// <summary>What the provider needs to start a payment. <see cref="Email"/> is passed on to the provider and is not stored by this service.</summary>
public sealed record CheckoutRequest(string OrderId, string Email, long GrossGrosze, string Description);

/// <summary>
/// The provider's answer to a checkout request. <see cref="RedirectUrl"/> is where the buyer pays (null when there is nothing to open);
/// <see cref="AutoPaid"/> means the payment is already settled (the mock only) and the service issues the licence at once.
/// </summary>
public sealed record CheckoutSession(string ProviderRef, string? RedirectUrl, bool AutoPaid);

public enum PaymentOutcome { Paid, Failed }

/// <summary>A verified, parsed payment notification. <see cref="AmountGrosze"/> is checked against the order before a licence is issued.</summary>
public sealed record PaymentEvent(string OrderId, PaymentOutcome Outcome, long AmountGrosze, string? ProviderRef);

public enum WebhookStatus { Ok, BadSignature, Malformed }
public sealed record WebhookResult(WebhookStatus Status, PaymentEvent? Event = null);

/// <summary>
/// Seam for the payment provider. A real Polish provider is NOT implemented here (the choice is an owner decision, docs/HUMAN-TODO.md): an adapter for it implements this
/// interface, and must
/// <list type="bullet">
/// <item>start a payment in <see cref="CreateCheckoutAsync"/> and return where the buyer pays (<see cref="CheckoutSession.AutoPaid"/> stays false);</item>
/// <item>verify the notification with the provider's own mechanism in <see cref="VerifyAndParseWebhook"/> (signature, shared secret or call-back), using constant-time comparison, and return <see cref="WebhookStatus.BadSignature"/> for anything it cannot prove genuine;</item>
/// <item>map the provider's payload to a <see cref="PaymentEvent"/> carrying our order id and the settled amount in grosze;</item>
/// <item>never log request bodies, card or personal data.</item>
/// </list>
/// </summary>
public interface IPaymentProvider
{
    string Name { get; }
    Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken ct);
    /// <param name="headers">Request headers, names case-insensitive.</param>
    WebhookResult VerifyAndParseWebhook(string rawBody, IReadOnlyDictionary<string, string> headers);
}

/// <summary>
/// Stage provider: every order is paid at once, no money moves. Its webhook uses the service's own envelope
/// (<c>{"orderId","status":"paid|failed","amountGrosze","providerRef"}</c>) signed with HMAC-SHA256 in the header <c>X-Kariera-Signature: sha256=&lt;hex&gt;</c>.
/// It is not a protection and must not run in production.
/// </summary>
public sealed class MockPaymentProvider(OrdersOptions options) : IPaymentProvider
{
    public const string SignatureHeader = "X-Kariera-Signature";
    public string Name => "mock";

    public Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken ct) =>
        Task.FromResult(new CheckoutSession("mock-" + request.OrderId, null, AutoPaid: true));

    public WebhookResult VerifyAndParseWebhook(string rawBody, IReadOnlyDictionary<string, string> headers)
    {
        if (!HmacSignature.IsValid(options.WebhookSecret, rawBody, headers.FirstOrDefault(h => string.Equals(h.Key, SignatureHeader, StringComparison.OrdinalIgnoreCase)).Value))
            return new WebhookResult(WebhookStatus.BadSignature);
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var status = root.GetProperty("status").GetString();
            var outcome = status switch { "paid" => PaymentOutcome.Paid, "failed" => PaymentOutcome.Failed, _ => (PaymentOutcome?)null };
            var orderId = root.GetProperty("orderId").GetString();
            if (outcome is null || string.IsNullOrEmpty(orderId)) return new WebhookResult(WebhookStatus.Malformed);
            var providerRef = root.TryGetProperty("providerRef", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            return new WebhookResult(WebhookStatus.Ok, new PaymentEvent(orderId, outcome.Value, root.GetProperty("amountGrosze").GetInt64(), providerRef));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new WebhookResult(WebhookStatus.Malformed);
        }
    }
}

/// <summary>HMAC-SHA256 of the raw body, compared in constant time. An empty secret rejects everything (fail closed).</summary>
public static class HmacSignature
{
    public static string Compute(string secret, string body) =>
        "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    public static bool IsValid(string secret, string body, string? header)
    {
        if (secret.Length == 0 || string.IsNullOrEmpty(header)) return false;
        var expected = Encoding.ASCII.GetBytes(Compute(secret, body));
        var given = Encoding.ASCII.GetBytes(header.Trim().ToLowerInvariant());
        return given.Length == expected.Length && CryptographicOperations.FixedTimeEquals(given, expected);
    }
}
