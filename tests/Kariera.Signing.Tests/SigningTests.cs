using System.Text;

namespace Kariera.Signing.Tests;

/// <summary>
/// Verification tests driven by <c>Fixtures/minisign</c>: signatures produced by the reference
/// <c>minisign</c> 0.11 CLI with synthetic throwaway keys. See the README in that folder for provenance and
/// the expected result of every vector, as confirmed with <c>minisign -V</c>.
/// </summary>
public class SigningTests : IDisposable
{
    private const string VectorTrustedComment = "timestamp:1700000000 file:manifest.json pack:synthetic-legal";

    private readonly string _dir = Directory.CreateTempSubdirectory("sigtests").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static string Fixture(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "minisign", name);

    private static string PublicKey(string name = "primary.pub") => File.ReadAllText(Fixture(name));

    private static SignatureCheck Check(string dataName, string sigName, string pubText)
    {
        var key = MinisignPublicKey.Parse(pubText);
        var sig = MinisignSignature.Parse(File.ReadAllText(Fixture(sigName)));
        using var data = File.OpenRead(Fixture(dataName));
        return MinisignVerifier.Verify(data, key, sig);
    }

    [Theory]
    [InlineData("manifest.json.minisig")]            // legacy "Ed" signature
    [InlineData("manifest-prehashed.json.minisig")]  // prehashed "ED" signature (CLI default)
    public void Reference_vector_verifies(string sigName)
    {
        var r = ManifestVerifier.Verify(Fixture("manifest.json"), Fixture(sigName), PublicKey());
        r.IsValid.ShouldBeTrue(string.Join("; ", r.Reasons));
        r.Reasons.ShouldBeEmpty();
        r.TrustedComment.ShouldBe(VectorTrustedComment);
    }

    [Theory]
    [InlineData("manifest.json.minisig")]
    [InlineData("manifest-prehashed.json.minisig")]
    public void Reference_vector_with_one_byte_changed_is_rejected(string sigName)
    {
        var check = Check("manifest-tampered.json", sigName, PublicKey());
        check.IsValid.ShouldBeFalse();
        check.Failure.ShouldBe(SignatureFailure.BadSignature);
        check.TrustedComment.ShouldBeNull();
    }

    [Fact]
    public void Tampered_manifest_is_rejected_through_file_api_with_reason()
    {
        var m = Path.Combine(_dir, "manifest.json");
        File.Copy(Fixture("manifest-tampered.json"), m);
        var r = ManifestVerifier.Verify(m, Fixture("manifest.json.minisig"), PublicKey());
        r.IsValid.ShouldBeFalse();
        r.Reasons.Single().ShouldContain("does not match the data");
        r.TrustedComment.ShouldBeNull();
    }

    [Fact]
    public void Tampered_signature_bit_is_rejected()
    {
        var check = Check("manifest.json", "manifest-sig-tampered.minisig", PublicKey());
        check.IsValid.ShouldBeFalse();
        check.Failure.ShouldBe(SignatureFailure.BadSignature);
    }

    [Fact]
    public void Edited_trusted_comment_is_rejected()
    {
        // The data and the Ed25519 signature are untouched; only the signed trusted comment text changed.
        var check = Check("manifest.json", "manifest-trusted-tampered.minisig", PublicKey());
        check.IsValid.ShouldBeFalse();
        check.Failure.ShouldBe(SignatureFailure.BadTrustedComment);
        check.TrustedComment.ShouldBeNull();
    }

    [Fact]
    public void Tampered_global_signature_is_rejected()
    {
        var check = Check("manifest.json", "manifest-global-tampered.minisig", PublicKey());
        check.IsValid.ShouldBeFalse();
        check.Failure.ShouldBe(SignatureFailure.BadTrustedComment);
    }

    [Fact]
    public void Signature_from_another_key_is_rejected_with_key_id_mismatch()
    {
        var r = ManifestVerifier.Verify(Fixture("manifest.json"), Fixture("manifest.json.minisig"), PublicKey("other.pub"));
        r.IsValid.ShouldBeFalse();
        r.Reasons.Single().ShouldContain("different key");
        Check("manifest.json", "manifest.json.minisig", PublicKey("other.pub")).Failure.ShouldBe(SignatureFailure.KeyIdMismatch);
    }

    [Fact]
    public void Public_key_with_changed_key_id_is_rejected()
    {
        var check = Check("manifest.json", "manifest.json.minisig", PublicKey("primary-idflip.pub"));
        check.IsValid.ShouldBeFalse();
        check.Failure.ShouldBe(SignatureFailure.KeyIdMismatch);
    }

    [Fact]
    public void Public_key_with_changed_key_bytes_is_rejected()
    {
        // Key id still matches, so the signature check itself must fail (or the key must not parse).
        var check = Check("manifest.json", "manifest.json.minisig", PublicKey("primary-keyflip.pub"));
        check.IsValid.ShouldBeFalse();
        check.Failure.ShouldBeOneOf(SignatureFailure.BadSignature, SignatureFailure.MalformedKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("untrusted comment: x\n")]
    [InlineData("untrusted comment: x\n!!!notbase64\ntrusted comment: y\nAAAA\n")]
    public void Malformed_signature_files_fail_without_throwing(string sig)
    {
        var s = Path.Combine(_dir, "manifest.sig");
        File.WriteAllText(s, sig);
        ManifestVerifier.Verify(Fixture("manifest.json"), s, PublicKey()).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Malformed_public_key_fails_without_throwing()
    {
        ManifestVerifier.Verify(Fixture("manifest.json"), Fixture("manifest.json.minisig"), "untrusted comment: k\nAAAA\n")
            .IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Missing_files_fail_without_throwing()
    {
        ManifestVerifier.Verify(Path.Combine(_dir, "none"), Path.Combine(_dir, "none.sig"), PublicKey()).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Public_key_and_signature_parse_reference_fields()
    {
        var key = MinisignPublicKey.Parse(PublicKey());
        // minisign prints the key id as hex most-significant byte first, but stores the 8 bytes in reverse order.
        key.KeyId.ShouldBe(Convert.FromHexString("29AA7E492C1A489B").Reverse().ToArray());
        key.UntrustedComment.ShouldBe("minisign public key 29AA7E492C1A489B");

        var legacy = MinisignSignature.Parse(File.ReadAllText(Fixture("manifest.json.minisig")));
        legacy.Prehashed.ShouldBeFalse();
        legacy.KeyId.ShouldBe(key.KeyId);
        legacy.TrustedComment.ShouldBe(VectorTrustedComment);
        legacy.UntrustedComment.ShouldBe("signature from minisign secret key (test)");
        legacy.Signature.Length.ShouldBe(64);
        legacy.GlobalSignature.Length.ShouldBe(64);

        var prehashed = MinisignSignature.Parse(File.ReadAllText(Fixture("manifest-prehashed.json.minisig")));
        prehashed.Prehashed.ShouldBeTrue();
        prehashed.KeyId.ShouldBe(key.KeyId);
    }

    [Fact]
    public void Crlf_line_endings_are_accepted()
    {
        var sigText = File.ReadAllText(Fixture("manifest.json.minisig")).Replace("\n", "\r\n");
        var s = Path.Combine(_dir, "manifest.json.minisig");
        File.WriteAllText(s, sigText);
        var pub = PublicKey().Replace("\n", "\r\n");
        ManifestVerifier.Verify(Fixture("manifest.json"), s, pub).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Sha256_matches_known_vector_and_streams()
    {
        FileHasher.Sha256Hex(new MemoryStream(Encoding.ASCII.GetBytes("abc")))
            .ShouldBe("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
        var big = new byte[300_000];
        var p = Path.Combine(_dir, "big"); File.WriteAllBytes(p, big);
        FileHasher.Sha256Hex(p).ShouldBe(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(big)));
    }
}
