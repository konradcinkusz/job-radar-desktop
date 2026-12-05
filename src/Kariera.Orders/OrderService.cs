using System.Security.Cryptography;
using Kariera.Signing;

namespace Kariera.Orders;

public sealed class OrderException(string code, string message) : Exception(message) { public string Code { get; } = code; }

/// <summary>Sends a licence to an address the buyer typed. A real mail transport is not built yet (docs/ORDERS.md); the stage default sends nothing.</summary>
public interface ILicenseMailer
{
    Task SendAsync(string email, string licenseToken, DateTimeOffset expiresAt, CancellationToken ct);
}

/// <summary>Stage default: sends nothing. The licence is shown on the order status page instead.</summary>
public sealed class NullLicenseMailer : ILicenseMailer
{
    public Task SendAsync(string email, string licenseToken, DateTimeOffset expiresAt, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>At most <c>ResendPerHour</c> resends per address hash per hour (in memory), so the endpoint cannot be used to flood a mailbox.</summary>
public sealed class ResendLimiter(OrdersOptions options, TimeProvider clock)
{
    private readonly Dictionary<string, Queue<DateTimeOffset>> _hits = [];

    public bool TryAcquire(string key)
    {
        var now = clock.GetUtcNow();
        lock (_hits)
        {
            if (!_hits.TryGetValue(key, out var q)) _hits[key] = q = new Queue<DateTimeOffset>();
            while (q.Count > 0 && now - q.Peek() >= TimeSpan.FromHours(1)) q.Dequeue();
            if (q.Count >= options.ResendPerHour) return false;
            q.Enqueue(now);
            return true;
        }
    }
}

/// <summary>Order lifecycle: create, pay (mock auto-pay or webhook), issue the signed licence, report status, resend.</summary>
public sealed class OrderService(OrdersOptions options, OrderStore store, IPaymentProvider provider, ILicenseMailer mailer, ResendLimiter limiter, TimeProvider clock)
{
    private readonly byte[] _signingKey = LicenseKeys.TryParsePrivateKey(options.LicenseSigningKey, out var k) ? k : throw new InvalidOperationException("LICENSE_SIGNING_KEY is not valid.");

    public async Task<OrderView> CreateAsync(CreateOrderRequest req, CancellationToken ct)
    {
        var email = EmailAddress.Normalize(req.Email) ?? throw new OrderException("invalid_email", "The e-mail address is not valid.");
        if (req.Product != OrdersOptions.ProductAnnual) throw new OrderException("unknown_product", "Unknown product.");

        var (net, vat) = Pricing.Split(options.GrossGrosze, options.VatRatePercent);
        var order = new OrderRecord(NewId("ord_", 16), EmailAddress.Hash(email, options.EmailHashPepper), EmailAddress.Mask(email), req.Product,
            net, vat, options.GrossGrosze, options.VatRatePercent, OrderStatus.Pending, clock.GetUtcNow(), null, null, null);
        store.Insert(order);

        var session = await provider.CreateCheckoutAsync(new CheckoutRequest(order.Id, email, order.GrossGrosze, "Kariera, yearly licence"), ct);
        store.SetProviderRef(order.Id, session.ProviderRef);
        if (session.AutoPaid) IssueIfPaid(order.Id);
        return View(store.Get(order.Id)!, session.RedirectUrl);
    }

    public OrderView? Get(string id) => store.Get(id) is { } o ? View(o, null) : null;

    public OrderRecord? GetRecord(string id) => store.Get(id);

    /// <summary>Applies a verified payment event. Returns false when it changed nothing (unknown order, repeated event, wrong amount).</summary>
    public bool Apply(PaymentEvent e)
    {
        var order = store.Get(e.OrderId);
        if (order is null) return false;
        if (e.Outcome == PaymentOutcome.Failed) return store.MarkFailed(order.Id);
        // A payment of the wrong amount never buys a licence.
        return e.AmountGrosze == order.GrossGrosze && IssueIfPaid(order.Id);
    }

    /// <summary>Always answers the same way (no hint whether the address has a licence); mails only when a paid order for that address exists.</summary>
    public async Task<bool> ResendAsync(string? rawEmail, CancellationToken ct)
    {
        var email = EmailAddress.Normalize(rawEmail) ?? throw new OrderException("invalid_email", "The e-mail address is not valid.");
        var hash = EmailAddress.Hash(email, options.EmailHashPepper);
        if (!limiter.TryAcquire(hash)) return false;
        var order = store.PaidByEmailHash(hash).FirstOrDefault(o => o.LicenseId is not null);
        if (order?.LicenseId is { } id && store.GetLicense(id) is { } lic)
            await mailer.SendAsync(email, Sign(lic), lic.ExpiresAt, ct);
        return true;
    }

    private bool IssueIfPaid(string orderId)
    {
        var now = clock.GetUtcNow();
        var lic = new LicenseRecord(NewId("lic_", 8), orderId, now, now.AddDays(options.LicenseDays), options.IncludedGrosze, OrdersOptions.ProductAnnual);
        return store.MarkPaid(orderId, now, lic);
    }

    private string Sign(LicenseRecord l) => LicenseToken.Sign(new LicensePayload(l.LicenseId, l.IssuedAt, l.ExpiresAt, l.IncludedGrosze, l.Plan), _signingKey);

    private OrderView View(OrderRecord o, string? checkoutUrl)
    {
        LicenseView? license = null;
        if (o.Status == OrderStatus.Paid && o.LicenseId is { } id && store.GetLicense(id) is { } l)
            license = new LicenseView(l.LicenseId, Sign(l), l.ExpiresAt, l.IncludedGrosze);
        return new OrderView(o.Id, o.Status, o.Product, o.NetGrosze, o.VatGrosze, o.GrossGrosze, o.VatRatePercent, o.EmailMasked, o.CreatedAt, o.PaidAt,
            o.Status == OrderStatus.Pending ? checkoutUrl : null, license);
    }

    /// <summary>Random, unguessable id: the order id is the only thing that protects the status page (it returns the licence).</summary>
    private static string NewId(string prefix, int bytes) => prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();
}
