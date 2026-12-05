using System.Text;
using System.Text.Json;

namespace Kariera.Signing.Tests;

/// <summary>Signed licence tokens: a forged, tampered, expired or foreign-key token is refused; all checks run offline with the public key only.</summary>
public class LicenseTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly (string PrivateSeed, string PublicKey) Pair = LicenseKeys.Generate();
    private static byte[] Priv => Convert.FromBase64String(Pair.PrivateSeed);
    private static byte[] Pub => Convert.FromBase64String(Pair.PublicKey);

    private static LicensePayload Payload(DateTimeOffset? exp = null, long credits = 2200) =>
        new("lic_synthetic0001", Now.AddDays(-1), exp ?? Now.AddDays(364), credits, "kariera-annual");

    [Fact]
    public void A_signed_token_verifies_offline_and_carries_the_payload()
    {
        var token = LicenseToken.Sign(Payload(), Priv);
        token.ShouldStartWith("KARIERA1.");
        token.Split('.').Length.ShouldBe(3);
        LicenseToken.LooksSigned(token).ShouldBeTrue();
        var r = LicenseToken.Verify(token, Pub, Now);
        r.IsValid.ShouldBeTrue();
        r.Payload!.LicenseId.ShouldBe("lic_synthetic0001");
        r.Payload.IncludedGrosze.ShouldBe(2200);
        r.Payload.Plan.ShouldBe("kariera-annual");
        r.Payload.ExpiresAt.ShouldBe(Now.AddDays(364));
    }

    [Fact]
    public void Signing_is_deterministic_so_a_resend_gives_the_same_token() =>
        LicenseToken.Sign(Payload(), Priv).ShouldBe(LicenseToken.Sign(Payload(), Priv));

    [Fact]
    public void An_expired_token_is_refused_but_still_shows_when_it_expired()
    {
        var token = LicenseToken.Sign(Payload(exp: Now.AddSeconds(-1)), Priv);
        var r = LicenseToken.Verify(token, Pub, Now);
        r.IsValid.ShouldBeFalse();
        r.Failure.ShouldBe(LicenseTokenFailure.Expired);
        r.Payload!.ExpiresAt.ShouldBe(Now.AddSeconds(-1));
    }

    [Fact]
    public void A_token_signed_with_another_key_is_refused_and_exposes_no_payload()
    {
        var other = LicenseKeys.Generate();
        var token = LicenseToken.Sign(Payload(), Convert.FromBase64String(other.PrivateSeed));
        var r = LicenseToken.Verify(token, Pub, Now);
        r.Failure.ShouldBe(LicenseTokenFailure.BadSignature);
        r.Payload.ShouldBeNull();
    }

    [Fact]
    public void Changing_the_payload_after_signing_breaks_the_signature()
    {
        var token = LicenseToken.Sign(Payload(credits: 100), Priv);
        var parts = token.Split('.');
        var json = Encoding.UTF8.GetString(Decode(parts[1])).Replace("\"credits\":100", "\"credits\":999999");
        var forged = $"{parts[0]}.{Encode(Encoding.UTF8.GetBytes(json))}.{parts[2]}";
        LicenseToken.Verify(forged, Pub, Now).Failure.ShouldBe(LicenseTokenFailure.BadSignature);
    }

    [Fact]
    public void Changing_the_signature_or_the_version_prefix_is_refused()
    {
        var token = LicenseToken.Sign(Payload(), Priv);
        var parts = token.Split('.');
        var sig = Decode(parts[2]);
        sig[0] ^= 1;
        LicenseToken.Verify($"{parts[0]}.{parts[1]}.{Encode(sig)}", Pub, Now).IsValid.ShouldBeFalse();
        LicenseToken.Verify($"KARIERA2.{parts[1]}.{parts[2]}", Pub, Now).IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("KARIERA-DEMO-abc")]
    [InlineData("KARIERA1.")]
    [InlineData("KARIERA1..")]
    [InlineData("KARIERA1.a.b")]
    [InlineData("KARIERA1.a.b.c")]
    [InlineData("KARIERA1.!!!.???")]
    public void Garbage_never_throws_and_is_refused(string? token)
    {
        var r = LicenseToken.Verify(token, Pub, Now);
        r.IsValid.ShouldBeFalse();
        r.Payload.ShouldBeNull();
    }

    [Fact]
    public void An_oversized_token_is_refused() =>
        LicenseToken.Verify("KARIERA1." + new string('A', 5000) + ".AA", Pub, Now).Failure.ShouldBe(LicenseTokenFailure.Malformed);

    [Fact]
    public void A_wrong_length_public_key_refuses_everything() =>
        LicenseToken.Verify(LicenseToken.Sign(Payload(), Priv), new byte[5], Now).IsValid.ShouldBeFalse();

    [Fact]
    public void A_signed_payload_with_an_unreadable_shape_is_refused()
    {
        // A genuine signature over a payload the format does not allow (negative credits) is still refused.
        var json = JsonSerializer.Serialize(new { v = 1, id = "lic_x", iat = Now.ToUnixTimeSeconds(), exp = Now.AddDays(1).ToUnixTimeSeconds(), credits = -5L, plan = "p" });
        LicenseToken.Verify(SignRaw(json), Pub, Now).Failure.ShouldBe(LicenseTokenFailure.Malformed);
        var v2 = JsonSerializer.Serialize(new { v = 2, id = "lic_x", iat = Now.ToUnixTimeSeconds(), exp = Now.AddDays(1).ToUnixTimeSeconds(), credits = 5L, plan = "p" });
        LicenseToken.Verify(SignRaw(v2), Pub, Now).Failure.ShouldBe(LicenseTokenFailure.UnsupportedVersion);
    }

    [Fact]
    public void A_token_issued_far_in_the_future_is_refused() =>
        LicenseToken.Verify(LicenseToken.Sign(new("lic_x", Now.AddDays(30), Now.AddDays(400), 1, "p"), Priv), Pub, Now).Failure.ShouldBe(LicenseTokenFailure.NotYetValid);

    [Fact]
    public void Key_helpers_accept_only_32_byte_base64()
    {
        LicenseKeys.TryParsePublicKey(Pair.PublicKey, out _).ShouldBeTrue();
        LicenseKeys.TryParsePrivateKey(Pair.PrivateSeed, out _).ShouldBeTrue();
        LicenseKeys.TryParsePublicKey("not base64!", out _).ShouldBeFalse();
        LicenseKeys.TryParsePublicKey(Convert.ToBase64String(new byte[31]), out _).ShouldBeFalse();
        LicenseKeys.TryParsePublicKey(null, out _).ShouldBeFalse();
    }

    private static string SignRaw(string json)
    {
        var head = LicenseToken.Prefix + Encode(Encoding.UTF8.GetBytes(json));
        using var key = NSec.Cryptography.Key.Import(NSec.Cryptography.SignatureAlgorithm.Ed25519, Priv, NSec.Cryptography.KeyBlobFormat.RawPrivateKey);
        return head + "." + Encode(NSec.Cryptography.SignatureAlgorithm.Ed25519.Sign(key, Encoding.ASCII.GetBytes(head)));
    }

    private static string Encode(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] Decode(string s) { s = s.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=')); }
}
