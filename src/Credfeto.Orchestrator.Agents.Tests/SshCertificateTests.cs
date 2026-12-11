using System;
using System.Linq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Certificates as ssh-add -l from OpenSSH 10.6p2 judges them (cert_parse), field by field, each from an ECDSA P-256
// CA that signs whatever the case holds (so only the field under test is wrong); the expected answers were checked
// against the real ssh-add serving the same shapes from a fake agent
public sealed class SshCertificateTests : TestBase
{
    [Theory]
    [InlineData("a certificate")]
    [InlineData("a type name ending in a NUL byte")]
    [InlineData("a host certificate")]
    [InlineData("an empty nonce")]
    [InlineData("a key id ending in a NUL byte")]
    [InlineData("256 principals")]
    [InlineData("no principals")]
    [InlineData("a critical option")]
    [InlineData("an extension with an empty value")]
    [InlineData("a reserved field that is not empty")]
    [InlineData("an expired certificate")]
    [InlineData("a certificate valid only in the future")]
    [InlineData("a signature type ending in a NUL byte")]
    [InlineData("an sk-ed25519 certificate")]
    [InlineData("an mldsa44-ed25519 certificate")]
    [InlineData("an ECDSA P-256 certificate")]
    [InlineData("an ECDSA P-384 certificate")]
    [InlineData("an ECDSA P-521 certificate")]
    [InlineData("an sk-ecdsa certificate")]
    [InlineData("a webauthn certificate with an empty application")]
    [InlineData("an ssh-rsa certificate")]
    [InlineData("an rsa-sha2-256 certificate")]
    [InlineData("an rsa-sha2-512 certificate")]
    public static void ACertificateSshAddReadsHasKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.KEYS, actual: SshIdentitiesAnswer.Judge(One(name)));
    }

    [Theory]
    [InlineData("a type name and nothing else")]
    [InlineData("a cut-short nonce")]
    [InlineData("an ed25519 key of 31 bytes")]
    [InlineData("an sk-ed25519 certificate with no application")]
    [InlineData("an ECDSA certificate for another curve's point")]
    [InlineData("an RSA certificate for a 1023-bit key")]
    [InlineData("a cut-short serial")]
    [InlineData("a certificate type of 0")]
    [InlineData("a certificate type of 3")]
    [InlineData("a key id with a NUL byte inside")]
    [InlineData("257 principals")]
    [InlineData("a principal with a NUL byte inside")]
    [InlineData("a byte after the last principal")]
    [InlineData("a cut-short validity")]
    [InlineData("a critical option with no value")]
    [InlineData("an extension with no value")]
    [InlineData("a byte after the last extension")]
    [InlineData("no reserved field")]
    [InlineData("no CA")]
    [InlineData("a CA of a certificate type")]
    [InlineData("a CA of an unknown type")]
    [InlineData("a CA with a byte after its key")]
    [InlineData("a CA with its point off the curve")]
    [InlineData("an empty CA")]
    [InlineData("no signature")]
    [InlineData("an empty signature")]
    [InlineData("a cut-short signature")]
    [InlineData("a signature type with a NUL byte inside")]
    [InlineData("a byte after the signature")]
    [InlineData("a signature over another key id")]
    [InlineData("a signature from another CA")]
    public static void ACertificateSshAddRejectsHasNoKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(One(name)));
    }

    [Theory]
    [InlineData("a certificate, then a good key", SshKeyState.KEYS)]
    [InlineData("a good key, then a certificate", SshKeyState.KEYS)]
    [InlineData("a bad certificate, then a good key", SshKeyState.NO_KEYS)]
    [InlineData("a certificate, then a bad key", SshKeyState.NO_KEYS)]
    [InlineData("an unknown key, then a certificate", SshKeyState.KEYS)]
    public static void AListingWithACertificateIsJudgedKeyByKey(string name, SshKeyState expected)
    {
        using SshTestEcdsaCa ca = new(256);
        SshTestCertificate certificate = new(ca.PublicKey());
        byte[] good = SshWire.Entry(Signed(ca: ca, certificate: certificate));
        byte[] bad = SshWire.Entry(
            Changed(ca: ca, certificate: certificate, field: SshTestCertificate.CertificateType, value: SshWire.U32(3))
        );
        byte[] key = SshWire.Entry(SshWire.Ed25519());

        byte[] reply = name switch
        {
            "a certificate, then a good key" => SshWire.Answer(2, good, key),
            "a good key, then a certificate" => SshWire.Answer(2, key, good),
            "a bad certificate, then a good key" => SshWire.Answer(2, bad, key),
            "a certificate, then a bad key" => SshWire.Answer(2, good, SshWire.Entry(SshWire.Ed25519(keyBytes: 31))),
            "an unknown key, then a certificate" => SshWire.Answer(
                2,
                SshWire.Entry(SshWire.Ed25519(type: "unknown@example.com")),
                good
            ),
            _ => throw SshWire.NoSuchReply(name),
        };

        Assert.Equal(expected: expected, actual: SshIdentitiesAnswer.Judge(reply));
    }

    private static byte[] One(string name)
    {
        using SshTestEcdsaCa ca = new(256);
        SshTestCertificate certificate = new(ca.PublicKey());

        byte[] blob = Keys(name: name, certificate: certificate, ca: ca)
            ?? Fields(name: name, certificate: certificate, ca: ca)
            ?? Lists(name: name, certificate: certificate, ca: ca)
            ?? Authorities(name: name, certificate: certificate, ca: ca)
            ?? Signatures(name: name, certificate: certificate, ca: ca)
            ?? throw SshWire.NoSuchReply(name);

        return SshWire.Answer(1, SshWire.Entry(blob));
    }

    private static byte[] Signed(SshTestEcdsaCa ca, SshTestCertificate certificate)
    {
        return certificate.Blob(ca.Sign(certificate.Signed()));
    }

    private static byte[] Changed(SshTestEcdsaCa ca, SshTestCertificate certificate, int field, byte[] value)
    {
        return Signed(ca: ca, certificate: certificate.With(field: field, value: value));
    }

    // The certified key, by type
    private static byte[]? Keys(string name, SshTestCertificate certificate, SshTestEcdsaCa ca)
    {
        byte[] ed25519 = SshWire.Str([.. Enumerable.Repeat(element: (byte)1, count: 32)]);
        byte[] rsa = [.. SshWire.Mpint(SshWire.Number(65537)), .. SshWire.Mpint(SshWire.Modulus(1024))];

        SshTestCertificate? changed = name switch
        {
            "a certificate" => certificate,
            "an sk-ed25519 certificate" => certificate.Of(
                type: "sk-ssh-ed25519-cert-v01@openssh.com",
                key: [.. ed25519, .. SshWire.Str("ssh:")]
            ),
            "an sk-ed25519 certificate with no application" => certificate.Of(
                type: "sk-ssh-ed25519-cert-v01@openssh.com",
                key: ed25519
            ),
            "an mldsa44-ed25519 certificate" => certificate.Of(
                type: "ssh-mldsa44-ed25519-cert",
                key: SshWire.Str([.. Enumerable.Repeat(element: (byte)1, count: 1344)])
            ),
            "an ECDSA P-256 certificate" => Ecdsa(certificate: certificate, bits: 256),
            "an ECDSA P-384 certificate" => Ecdsa(certificate: certificate, bits: 384),
            "an ECDSA P-521 certificate" => Ecdsa(certificate: certificate, bits: 521),
            "an ECDSA certificate for another curve's point" => certificate.Of(
                type: "ecdsa-sha2-nistp256-cert-v01@openssh.com",
                key: [.. SshWire.Str("nistp256"), .. SshWire.Str(SshWire.Generator(384))]
            ),
            "an sk-ecdsa certificate" => certificate.Of(
                type: "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
                key: [.. EcdsaKey(256), .. SshWire.Str("ssh:")]
            ),
            "a webauthn certificate with an empty application" => certificate.Of(
                type: "webauthn-sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
                key: [.. EcdsaKey(256), .. SshWire.Str(string.Empty)]
            ),
            "an ssh-rsa certificate" => certificate.Of(type: "ssh-rsa-cert-v01@openssh.com", key: rsa),
            "an rsa-sha2-256 certificate" => certificate.Of(type: "rsa-sha2-256-cert-v01@openssh.com", key: rsa),
            "an rsa-sha2-512 certificate" => certificate.Of(type: "rsa-sha2-512-cert-v01@openssh.com", key: rsa),
            "an RSA certificate for a 1023-bit key" => certificate.Of(
                type: "ssh-rsa-cert-v01@openssh.com",
                key: [.. SshWire.Mpint(SshWire.Number(65537)), .. SshWire.Mpint(SshWire.Modulus(1023))]
            ),
            "an ed25519 key of 31 bytes" => certificate.With(
                field: SshTestCertificate.Key,
                value: SshWire.Str([.. Enumerable.Repeat(element: (byte)1, count: 31)])
            ),
            _ => null,
        };

        return changed is null ? null : Signed(ca: ca, certificate: changed);
    }

    private static SshTestCertificate Ecdsa(SshTestCertificate certificate, int bits)
    {
        string curve = "nistp" + bits.ToString(System.Globalization.CultureInfo.InvariantCulture);

        return certificate.Of(type: "ecdsa-sha2-" + curve + "-cert-v01@openssh.com", key: EcdsaKey(bits));
    }

    // The curve name and point of an ECDSA key's blob, after its type
    private static byte[] EcdsaKey(int bits)
    {
        byte[] blob = SshWire.Ecdsa(bits);

        return blob[(4 + "ecdsa-sha2-nistp256".Length)..];
    }

    // The type name, the nonce and the fixed-size fields
    private static byte[]? Fields(string name, SshTestCertificate certificate, SshTestEcdsaCa ca)
    {
        (int Field, byte[] Value)? change = name switch
        {
            "a type name ending in a NUL byte" => (
                SshTestCertificate.Type,
                SshWire.Str("ssh-ed25519-cert-v01@openssh.com\0")
            ),
            "a host certificate" => (SshTestCertificate.CertificateType, SshWire.U32(2)),
            "a certificate type of 0" => (SshTestCertificate.CertificateType, SshWire.U32(0)),
            "a certificate type of 3" => (SshTestCertificate.CertificateType, SshWire.U32(3)),
            "an empty nonce" => (SshTestCertificate.Nonce, SshWire.Str([])),
            "a key id ending in a NUL byte" => (SshTestCertificate.KeyId, SshWire.Str("id\0")),
            "a key id with a NUL byte inside" => (SshTestCertificate.KeyId, SshWire.Str("i\0d")),
            "an expired certificate" => (SshTestCertificate.Validity, Validity(after: 0, before: 1)),
            "a certificate valid only in the future" => (
                SshTestCertificate.Validity,
                Validity(after: ulong.MaxValue - 1, before: ulong.MaxValue)
            ),
            _ => null,
        };

        return change is { } changed
            ? Changed(ca: ca, certificate: certificate, field: changed.Field, value: changed.Value)
            : Truncated(name: name, certificate: certificate);
    }

    // A blob that ends inside or just before a field
    private static byte[]? Truncated(string name, SshTestCertificate certificate)
    {
        byte[] start = SshWire.Str("ssh-ed25519-cert-v01@openssh.com");
        byte[] signed = certificate.Signed();

        return name switch
        {
            "a type name and nothing else" => start,
            "a cut-short nonce" => [.. start, .. SshWire.U32(5), .. "non"u8],
            "a cut-short serial" => signed[..(certificate.Offset(SshTestCertificate.Serial) + 4)],
            "a cut-short validity" => signed[..(certificate.Offset(SshTestCertificate.Validity) + 12)],
            "no reserved field" => signed[..certificate.Offset(SshTestCertificate.Reserved)],
            "no CA" => signed[..certificate.Offset(SshTestCertificate.Authority)],
            _ => null,
        };
    }

    // The principals, the critical options, the extensions and the reserved field
    private static byte[]? Lists(string name, SshTestCertificate certificate, SshTestEcdsaCa ca)
    {
        byte[] option = [.. SshWire.Str("force-command"), .. SshWire.Str(SshWire.Str("/bin/true"))];
        byte[] extension = [.. SshWire.Str("permit-pty"), .. SshWire.Str([])];

        (int Field, byte[] Value)? change = name switch
        {
            "256 principals" => (SshTestCertificate.Principals, Principals(256)),
            "257 principals" => (SshTestCertificate.Principals, Principals(257)),
            "no principals" => (SshTestCertificate.Principals, SshWire.Str([])),
            "a principal with a NUL byte inside" => (SshTestCertificate.Principals, SshWire.Str(SshWire.Str("u\0x"))),
            "a byte after the last principal" => (SshTestCertificate.Principals, SshWire.Str([.. SshWire.Str("u"), 0])),
            "a critical option" => (SshTestCertificate.Options, SshWire.Str(option)),
            "a critical option with no value" => (
                SshTestCertificate.Options,
                SshWire.Str(SshWire.Str("force-command"))
            ),
            "an extension with an empty value" => (SshTestCertificate.Extensions, SshWire.Str(extension)),
            "an extension with no value" => (SshTestCertificate.Extensions, SshWire.Str(SshWire.Str("permit-pty"))),
            "a byte after the last extension" => (SshTestCertificate.Extensions, SshWire.Str([.. extension, 0])),
            "a reserved field that is not empty" => (SshTestCertificate.Reserved, SshWire.Str("reserved")),
            _ => null,
        };

        return change is { } changed
            ? Changed(ca: ca, certificate: certificate, field: changed.Field, value: changed.Value)
            : null;
    }

    // The CA key's string
    private static byte[]? Authorities(string name, SshTestCertificate certificate, SshTestEcdsaCa ca)
    {
        byte[] key = ca.PublicKey();
        byte[] fields = key[(4 + ca.Type.Length)..];
        byte[] g = SshWire.Generator(256);

        byte[]? authority = name switch
        {
            "a CA of a certificate type" => [.. SshWire.Str(ca.Type + "-cert-v01@openssh.com"), .. fields],
            "a CA of an unknown type" => [.. SshWire.Str("unknown@example.com"), .. fields],
            "a CA with a byte after its key" => [.. key, 0],
            "a CA with its point off the curve" => SshWire.Ecdsa(point: [.. g[..^1], (byte)(g[^1] ^ 1)]),
            "an empty CA" => [],
            _ => null,
        };

        return authority is null
            ? null
            : Changed(
                ca: ca,
                certificate: certificate,
                field: SshTestCertificate.Authority,
                value: SshWire.Str(authority)
            );
    }

    // The signature string and what follows it
    private static byte[]? Signatures(string name, SshTestCertificate certificate, SshTestEcdsaCa ca)
    {
        byte[] signed = certificate.Signed();
        (System.Numerics.BigInteger r, System.Numerics.BigInteger s) = ca.Numbers(signed);
        using SshTestEcdsaCa other = new(256);

        return name switch
        {
            "a signature type ending in a NUL byte" => certificate.Blob(ca.Signature(r: r, s: s, type: ca.Type + "\0")),
            "a signature type with a NUL byte inside" => certificate.Blob(SshWire.Str("ecdsa\0x")),
            "no signature" => signed,
            "an empty signature" => certificate.Blob([]),
            "a cut-short signature" => [.. signed, .. SshWire.U32(100), .. ca.Sign(signed)[..20]],
            "a byte after the signature" => [.. certificate.Blob(ca.Sign(signed)), 0],
            "a signature over another key id" => certificate
                .With(field: SshTestCertificate.KeyId, value: SshWire.Str("iX"))
                .Blob(ca.Sign(signed)),
            "a signature from another CA" => certificate.Blob(other.Sign(signed)),
            _ => null,
        };
    }

    private static byte[] Validity(ulong after, ulong before)
    {
        return [.. SshWire.U64(after), .. SshWire.U64(before)];
    }

    private static byte[] Principals(int count)
    {
        return SshWire.Str([
            .. Enumerable.Repeat(element: SshWire.Str("u"), count: count).SelectMany(principal => principal),
        ]);
    }
}
