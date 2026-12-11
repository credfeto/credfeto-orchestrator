using System;
using System.Numerics;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Certificates from RSA CAs as ssh-add -l from OpenSSH 10.6p2 (ssh_rsa_verify, then OpenSSL 4.1.1's RSA_verify)
// checks them: signed by a key .NET makes, or under exponent 1, where a signature is its own encoded message, so the
// padding checks can be reached one by one. The expected answers were checked against the real ssh-add serving the
// same shapes from a fake agent.
public sealed class SshCertificateRsaTests : TestBase
{
    private const string RSA_SHA2_512 = "rsa-sha2-512";

    private static readonly Lazy<SshTestRsaCa> Rsa2048 = new(() => SshTestRsaCa.Create(2048));

    [Theory]
    [InlineData("an rsa-sha2-512 signature")]
    [InlineData("an rsa-sha2-256 signature")]
    [InlineData("an ssh-rsa signature")]
    [InlineData("an ssh-rsa signature on an rsa-sha2-512 certificate")]
    [InlineData("exponent 1, the signature its own message")]
    [InlineData("exponent 1, the signature without its leading zero byte")]
    public static void ASignatureOpenSslAcceptsHasKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    [Theory]
    [InlineData("an rsa-sha2-384 signature")]
    [InlineData("an rsa-sha2-512 signature typed rsa-sha2-256")]
    [InlineData("an rsa-sha2-512 signature typed ssh-rsa")]
    [InlineData("a signature over another key id")]
    [InlineData("a byte after the signature")]
    [InlineData("no signature blob")]
    [InlineData("exponent 1, the signature one byte longer than the modulus")]
    [InlineData("exponent 1, the signature equal to the modulus")]
    [InlineData("exponent 1, block type 2")]
    [InlineData("exponent 1, a zero byte in the padding")]
    [InlineData("exponent 1, a SHA-256 DigestInfo typed rsa-sha2-512")]
    [InlineData("exponent 1, an even modulus")]
    [InlineData("exponent 0")]
    public static void ASignatureOpenSslRejectsHasNoKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    // Adding (p - 1)(q - 1) to the exponent leaves every signature valid in arithmetic, so only OpenSSL's limits on
    // the exponent decide: none up to 3072 bits but that it is less than the modulus, then at most 64 bits
    [Theory]
    [InlineData(3072, 1, SshKeyState.KEYS)]
    [InlineData(4096, 1, SshKeyState.NO_KEYS)]
    [InlineData(2048, 2, SshKeyState.NO_KEYS)]
    public static void AnExponentOpenSslLimitsIsJudgedAsSshAddJudgesIt(int bits, int phis, SshKeyState expected)
    {
        SshTestRsaCa ca = bits == 2048 ? Rsa2048.Value : SshTestRsaCa.Create(bits);
        SshTestCertificate certificate = new(ca.PublicKey(exponent: ca.Exponent + phis * ca.Phi));

        Assert.Equal(
            expected: expected,
            actual: SshIdentitiesAnswer.Judge(SshWire.One(certificate.Blob(ca.Sign(certificate.Signed()))))
        );
    }

    private static byte[] Reply(string name)
    {
        return SshWire.One(
            Signed(name)
                ?? Relabelled(name)
                ?? ExponentOne(name)
                ?? Others(name)
                ?? throw new ArgumentOutOfRangeException(
                    paramName: nameof(name),
                    actualValue: name,
                    message: "No such reply"
                )
        );
    }

    private static byte[]? Signed(string name)
    {
        SshTestRsaCa ca = Rsa2048.Value;
        SshTestCertificate certificate = new(ca.PublicKey());

        (SshTestCertificate Certificate, string Algorithm)? signing = name switch
        {
            "an rsa-sha2-512 signature" => (certificate, RSA_SHA2_512),
            "an rsa-sha2-256 signature" => (certificate, "rsa-sha2-256"),
            "an ssh-rsa signature" => (certificate, "ssh-rsa"),
            "an ssh-rsa signature on an rsa-sha2-512 certificate" => (
                certificate.Of(
                    type: "rsa-sha2-512-cert-v01@openssh.com",
                    key: [.. SshWire.Mpint(SshWire.Number(65537)), .. SshWire.Mpint(SshWire.Modulus(1024))]
                ),
                "ssh-rsa"
            ),
            _ => null,
        };

        return signing is { } chosen
            ? chosen.Certificate.Blob(ca.Sign(data: chosen.Certificate.Signed(), algorithm: chosen.Algorithm))
            : null;
    }

    // An rsa-sha2-512 signature under another type name
    private static byte[]? Relabelled(string name)
    {
        string? type = name switch
        {
            "an rsa-sha2-384 signature" => "rsa-sha2-384",
            "an rsa-sha2-512 signature typed rsa-sha2-256" => "rsa-sha2-256",
            "an rsa-sha2-512 signature typed ssh-rsa" => "ssh-rsa",
            _ => null,
        };

        if (type is null)
        {
            return null;
        }

        SshTestRsaCa ca = Rsa2048.Value;
        SshTestCertificate certificate = new(ca.PublicKey());
        byte[] blob = ca.Raw(ca.Encode(algorithm: RSA_SHA2_512, data: certificate.Signed()));

        return certificate.Blob(SshTestRsaCa.Signature(type: type, blob: blob));
    }

    private static byte[]? Others(string name)
    {
        SshTestRsaCa ca = Rsa2048.Value;
        SshTestCertificate certificate = new(ca.PublicKey());
        byte[] signature = ca.Sign(certificate.Signed());

        return name switch
        {
            "a signature over another key id" => certificate
                .With(field: SshTestCertificate.KeyId, value: SshWire.Str("iX"))
                .Blob(signature),
            "a byte after the signature" => certificate.Blob([.. signature, 0]),
            "no signature blob" => certificate.Blob(SshWire.Str(RSA_SHA2_512)),
            _ => null,
        };
    }

    // A 2048-bit modulus with no private key, under exponent 1
    private static byte[]? ExponentOne(string name)
    {
        byte[] modulus = SshWire.Modulus(2048);
        SshTestRsaCa ca = SshTestRsaCa.FromModulus(modulus);
        SshTestCertificate certificate = new(ca.PublicKey());
        byte[] encoded = ca.Encode(algorithm: RSA_SHA2_512, data: certificate.Signed());

        byte[]? blob = name switch
        {
            "exponent 1, the signature its own message" => encoded,
            "exponent 1, the signature without its leading zero byte" => encoded[1..],
            "exponent 1, the signature one byte longer than the modulus" => [0, .. encoded],
            "exponent 1, the signature equal to the modulus" => modulus,
            "exponent 1, block type 2" => [0, 2, .. encoded[2..]],
            "exponent 1, a zero byte in the padding" => [.. encoded[..20], 0, .. encoded[21..]],
            "exponent 1, a SHA-256 DigestInfo typed rsa-sha2-512" => ca.Encode(
                algorithm: "rsa-sha2-256",
                data: certificate.Signed()
            ),
            _ => null,
        };

        return blob is null
            ? OddExponentOne(name: name, modulus: modulus)
            : certificate.Blob(SshTestRsaCa.Signature(type: RSA_SHA2_512, blob: blob));
    }

    private static byte[]? OddExponentOne(string name, byte[] modulus)
    {
        return name switch
        {
            "exponent 1, an even modulus" => EvenModulus(modulus),
            "exponent 0" => ExponentZero(modulus),
            _ => null,
        };
    }

    // The modulus less one, so even: the signature would hold but for BN_mod_exp_mont refusing an even modulus
    private static byte[] EvenModulus(byte[] modulus)
    {
        byte[] even = [.. modulus];
        even[^1] &= 0xfe;
        SshTestRsaCa ca = SshTestRsaCa.FromModulus(even);
        SshTestCertificate certificate = new(ca.PublicKey());
        byte[] encoded = ca.Encode(algorithm: RSA_SHA2_512, data: certificate.Signed());

        return certificate.Blob(SshTestRsaCa.Signature(type: RSA_SHA2_512, blob: encoded));
    }

    // Under exponent 0 every signature recovers as 1
    private static byte[] ExponentZero(byte[] modulus)
    {
        SshTestRsaCa ca = SshTestRsaCa.FromModulus(modulus);
        SshTestCertificate certificate = new(ca.PublicKey(exponent: BigInteger.Zero));

        return certificate.Blob(SshTestRsaCa.Signature(type: RSA_SHA2_512, blob: [1]));
    }
}
