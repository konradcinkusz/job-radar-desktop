using System.Globalization;
using Kariera.Signing;

namespace Kariera.Orders;

/// <summary>All settings of the orders service, read once from configuration (environment variables in production). Secrets come only from the environment (Fly secrets).</summary>
public sealed class OrdersOptions
{
    public const string ProductAnnual = "kariera-annual";

    public string DbPath { get; init; } = "/data/orders.db";
    /// <summary>Payment provider name. Only <c>mock</c> exists (auto-paid, for stage); see <c>IPaymentProvider</c> for the contract of a real one.</summary>
    public string PaymentProvider { get; init; } = "mock";
    /// <summary>Secret for the HMAC-SHA256 signature of payment webhooks (<c>PAYMENT_WEBHOOK_SECRET</c>). Empty means every webhook is rejected.</summary>
    public string WebhookSecret { get; init; } = "";
    /// <summary>Base64 of the raw 32-byte Ed25519 seed that signs licences (<c>LICENSE_SIGNING_KEY</c>). Secret.</summary>
    public string LicenseSigningKey { get; init; } = "";
    /// <summary>Secret pepper for the e-mail hash (<c>EMAIL_HASH_PEPPER</c>): without it the hashes of known addresses cannot be guessed from a copy of the database.</summary>
    public string EmailHashPepper { get; init; } = "";
    /// <summary>Gross price of the annual licence in grosze. Working assumption: 50 zł gross (docs/HUMAN-TODO.md, business decisions).</summary>
    public long GrossGrosze { get; init; } = 5000;
    public int VatRatePercent { get; init; } = 23;
    public int LicenseDays { get; init; } = 365;
    /// <summary>Credits included with the licence, in grosze; the proxy uses it as the starting balance.</summary>
    public long IncludedGrosze { get; init; } = 2200;
    public int ResendPerHour { get; init; } = 3;

    public static OrdersOptions From(IConfiguration c)
    {
        var d = new OrdersOptions();
        return new OrdersOptions
        {
            DbPath = c["DB_PATH"] ?? d.DbPath,
            PaymentProvider = c["PAYMENT_PROVIDER"] ?? d.PaymentProvider,
            WebhookSecret = c["PAYMENT_WEBHOOK_SECRET"] ?? "",
            LicenseSigningKey = c["LICENSE_SIGNING_KEY"]?.Trim() ?? "",
            EmailHashPepper = c["EMAIL_HASH_PEPPER"] ?? "",
            GrossGrosze = Num(c["PRICE_GROSS_GROSZE"], d.GrossGrosze),
            VatRatePercent = (int)Num(c["VAT_RATE_PERCENT"], d.VatRatePercent),
            LicenseDays = (int)Num(c["LICENSE_DAYS"], d.LicenseDays),
            IncludedGrosze = Num(c["INCLUDED_GROSZE"], d.IncludedGrosze),
            ResendPerHour = (int)Num(c["RESEND_PER_HOUR"], d.ResendPerHour),
        };
    }

    /// <summary>Fails fast at startup instead of issuing unusable licences or hashing e-mails without a pepper.</summary>
    public void Validate()
    {
        if (!LicenseKeys.TryParsePrivateKey(LicenseSigningKey, out _))
            throw new InvalidOperationException("LICENSE_SIGNING_KEY is missing or is not a base64 32-byte Ed25519 seed (see scripts/gen-license-keys.sh).");
        if (EmailHashPepper.Length < 16) throw new InvalidOperationException("EMAIL_HASH_PEPPER is missing or shorter than 16 characters.");
        if (GrossGrosze <= 0 || VatRatePercent < 0 || LicenseDays <= 0 || IncludedGrosze < 0) throw new InvalidOperationException("Price, VAT, licence days or included credits are out of range.");
    }

    private static long Num(string? s, long fallback) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
}
