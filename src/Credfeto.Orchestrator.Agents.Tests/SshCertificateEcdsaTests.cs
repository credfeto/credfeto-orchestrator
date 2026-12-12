using System;
using System.Numerics;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Certificates from ECDSA CAs as ssh-add -l from OpenSSH 10.6p2 (ssh_ecdsa_verify, then OpenSSL 4.1.1's
// ossl_ecdsa_simple_verify_sig) checks them, each signed by a CA key .NET makes; the expected answers were checked
// against the real ssh-add serving the same shapes from a fake agent
public sealed class SshCertificateEcdsaTests : TestBase
{
    [Theory]
    [InlineData(256, "a signature")]
    [InlineData(384, "a signature")]
    [InlineData(521, "a signature")]
    [InlineData(256, "n - s")]
    [InlineData(384, "n - s")]
    [InlineData(521, "n - s")]
    [InlineData(256, "r with needless leading zero bytes")]
    public static void ASignatureOpenSslAcceptsHasKeys(int bits, string name)
    {
        Assert.Equal(expected: SshKeyState.KEYS, actual: SshIdentitiesAnswer.Judge(Reply(bits: bits, name: name)));
    }

    [Theory]
    [InlineData(256, "r + n")]
    [InlineData(384, "r + n")]
    [InlineData(521, "r + n")]
    [InlineData(256, "s + n")]
    [InlineData(521, "s + n")]
    [InlineData(256, "r = 0")]
    [InlineData(256, "s = 0")]
    [InlineData(256, "r = n")]
    [InlineData(256, "a negative r")]
    [InlineData(256, "a byte after s")]
    [InlineData(256, "no s")]
    [InlineData(256, "a byte after the numbers")]
    [InlineData(256, "a signature typed for P-384")]
    [InlineData(384, "a signature typed for P-256")]
    [InlineData(256, "a signature typed ssh-ed25519")]
    [InlineData(256, "a signature from another key")]
    [InlineData(384, "a signature over another key id")]
    public static void ASignatureOpenSslRejectsHasNoKeys(int bits, string name)
    {
        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(Reply(bits: bits, name: name)));
    }

    private static byte[] Reply(int bits, string name)
    {
        using SshTestEcdsaCa ca = new(bits);
        SshTestCertificate certificate = new(ca.PublicKey());
        (BigInteger r, BigInteger s) = ca.Numbers(certificate.Signed());

        byte[] signature = Numbers(ca: ca, name: name, r: r, s: s)
            ?? Wrappings(ca: ca, name: name, r: r, s: s)
            ?? Others(ca: ca, certificate: certificate, name: name)
            ?? throw SshWire.NoSuchReply(name);

        return SshWire.One(certificate.Blob(signature));
    }

    // r and s changed, in the usual wrapping
    private static byte[]? Numbers(SshTestEcdsaCa ca, string name, BigInteger r, BigInteger s)
    {
        BigInteger n = ca.Order;

        (BigInteger R, BigInteger S)? numbers = name switch
        {
            "a signature" => (r, s),
            "n - s" => (r, n - s),
            "r + n" => (r + n, s),
            "s + n" => (r, s + n),
            "r = 0" => (BigInteger.Zero, s),
            "s = 0" => (r, BigInteger.Zero),
            "r = n" => (n, s),
            _ => null,
        };

        return numbers is { } changed ? ca.Signature(r: changed.R, s: changed.S) : null;
    }

    // r and s as signed, wrapped otherwise
    private static byte[]? Wrappings(SshTestEcdsaCa ca, string name, BigInteger r, BigInteger s)
    {
        byte[] mpintR = SshWire.Mpint(SshWire.Magnitude(r));
        byte[] mpintS = SshWire.Mpint(SshWire.Magnitude(s));

        return name switch
        {
            "r with needless leading zero bytes" => Wrapped(
                ca: ca,
                numbers: [.. SshWire.Str([0, 0, .. SshWire.Magnitude(r)]), .. mpintS]
            ),
            "a negative r" => Wrapped(ca: ca, numbers: [.. SshWire.Str([0x80, .. SshWire.Magnitude(r)]), .. mpintS]),
            "no s" => Wrapped(ca: ca, numbers: mpintR),
            "a byte after s" => Wrapped(ca: ca, numbers: [.. mpintR, .. mpintS, 0]),
            "a byte after the numbers" => [.. ca.Signature(r: r, s: s), 0],
            "a signature typed for P-384" => ca.Signature(r: r, s: s, type: "ecdsa-sha2-nistp384"),
            "a signature typed for P-256" => ca.Signature(r: r, s: s, type: "ecdsa-sha2-nistp256"),
            "a signature typed ssh-ed25519" => ca.Signature(r: r, s: s, type: "ssh-ed25519"),
            _ => null,
        };
    }

    private static byte[]? Others(SshTestEcdsaCa ca, SshTestCertificate certificate, string name)
    {
        using SshTestEcdsaCa other = new(256);

        return name switch
        {
            "a signature from another key" => other.Sign(certificate.Signed()),
            "a signature over another key id" => ca.Sign(
                certificate.With(field: SshTestCertificate.KeyId, value: SshWire.Str("iX")).Signed()
            ),
            _ => null,
        };
    }

    private static byte[] Wrapped(SshTestEcdsaCa ca, byte[] numbers)
    {
        return [.. SshWire.Str(ca.Type), .. SshWire.Str(numbers)];
    }
}
