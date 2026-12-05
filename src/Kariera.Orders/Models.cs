using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace Kariera.Orders;

public static class OrderStatus
{
    public const string Pending = "pending";
    public const string Paid = "paid";
    public const string Failed = "failed";
}

/// <summary>
/// What an order record keeps. Data minimisation: the e-mail address itself is never stored, only a keyed hash (to find the order again
/// when the buyer asks for a resend) and a masked form for support. Amounts are in grosze.
/// </summary>
public sealed record OrderRecord(string Id, string EmailHash, string EmailMasked, string Product, long NetGrosze, long VatGrosze, long GrossGrosze,
    int VatRatePercent, string Status, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt, string? ProviderRef, string? LicenseId);

/// <summary>An issued licence. The token is not stored: Ed25519 signing is deterministic, so it is re-created from this record when needed.</summary>
public sealed record LicenseRecord(string LicenseId, string OrderId, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, long IncludedGrosze, string Plan);

public sealed record LicenseView(string LicenseId, string Token, DateTimeOffset ExpiresAt, long IncludedGrosze);

public sealed record OrderView(string Id, string Status, string Product, long NetGrosze, long VatGrosze, long GrossGrosze, int VatRatePercent,
    string EmailMasked, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt, string? CheckoutUrl, LicenseView? License);

public sealed record CreateOrderRequest(string? Email, string? Product);
public sealed record ResendRequest(string? Email);
public sealed record OrderError(string Code, string Message);

/// <summary>Net/VAT/gross from the gross price. Net is rounded to the nearest grosz and VAT is the remainder, so net + VAT = gross always.</summary>
public static class Pricing
{
    public static (long Net, long Vat) Split(long gross, int vatPercent)
    {
        var net = (long)Math.Round(gross * 100m / (100 + vatPercent), MidpointRounding.AwayFromZero);
        return (net, gross - net);
    }

    public static string Format(long grosze) => $"{grosze / 100}.{grosze % 100:00} PLN";
}

public static class EmailAddress
{
    /// <summary>Lower-cases and trims; null when the text is not a plausible single address.</summary>
    public static string? Normalize(string? email)
    {
        var e = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(e) || e.Length > 254 || e.Any(char.IsWhiteSpace)) return null;
        try { return MailAddress.TryCreate(e, out var m) && m.Address == e && m.Host.Contains('.') ? e : null; }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Keyed hash (HMAC-SHA256 with the pepper) used to look an order up by address without storing the address.</summary>
    public static string Hash(string normalized, string pepper) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(pepper), Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();

    /// <summary>For support: first character of the local part and the domain, for example <c>a***@example.com</c>.</summary>
    public static string Mask(string normalized)
    {
        var at = normalized.LastIndexOf('@');
        return normalized[0] + "***" + normalized[at..];
    }
}
