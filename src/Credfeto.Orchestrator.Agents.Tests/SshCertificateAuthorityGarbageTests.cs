using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Certificates from security key and ML-DSA-44 with ed25519 CAs whose signature is only a type and three bytes, or
// that fail another check: each fails the listing, as it does for ssh-add, whether or not a good key follows
public sealed class SshCertificateAuthorityGarbageTests : TestBase
{
    private const string SK_ED25519 = "sk-ssh-ed25519@openssh.com";

    [Theory]
    [InlineData("an sk-ed25519 CA")]
    [InlineData("an sk-ecdsa CA")]
    [InlineData("a webauthn CA")]
    [InlineData("an mldsa44-ed25519 CA")]
    [InlineData("an sk-ed25519 CA, a signature of only a type")]
    [InlineData("an sk-ed25519 CA's certificate, then a good key")]
    [InlineData("an sk-ed25519 CA, an empty signature")]
    [InlineData("an sk-ed25519 CA, a signature type with a NUL byte inside")]
    [InlineData("an sk-ed25519 CA, a certificate type of 3")]
    [InlineData("an sk-ed25519 CA with a byte after its key")]
    [InlineData("an sk-ed25519 CA with no application")]
    [InlineData("an sk-ed25519 CA's certificate, then a bad key")]
    [InlineData("a bad key, then an sk-ed25519 CA's certificate")]
    public static void ACertificateWithAGarbageSignatureOrThatFailsElsewhereHasNoKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    private static byte[] Reply(string name)
    {
        byte[] authority = [.. SshWire.Ed25519(type: SK_ED25519), .. SshWire.Str("ssh:")];
        SshTestCertificate certificate = new(authority);
        byte[] good = certificate.Blob(Signature());
        byte[] bad = SshWire.Ed25519(keyBytes: 31);

        return name switch
        {
            "an sk-ed25519 CA's certificate, then a good key" => SshWire.Answer(
                2,
                SshWire.Entry(good),
                SshWire.Entry(SshWire.Ed25519())
            ),
            "an sk-ed25519 CA's certificate, then a bad key" => SshWire.Answer(
                2,
                SshWire.Entry(good),
                SshWire.Entry(bad)
            ),
            "a bad key, then an sk-ed25519 CA's certificate" => SshWire.Answer(
                2,
                SshWire.Entry(bad),
                SshWire.Entry(good)
            ),
            _ => SshWire.One(Authorities(name) ?? Changes(name: name, certificate: certificate)),
        };
    }

    private static byte[]? Authorities(string name)
    {
        byte[]? authority = name switch
        {
            "an sk-ed25519 CA" => [.. SshWire.Ed25519(type: SK_ED25519), .. SshWire.Str("ssh:")],
            "an sk-ecdsa CA" => [.. SshWire.Ecdsa(type: "sk-ecdsa-sha2-nistp256@openssh.com"), .. SshWire.Str("ssh:")],
            "a webauthn CA" =>
            [
                .. SshWire.Ecdsa(type: "webauthn-sk-ecdsa-sha2-nistp256@openssh.com"),
                .. SshWire.Str(string.Empty),
            ],
            "an mldsa44-ed25519 CA" => SshWire.Ed25519(keyBytes: 1344, type: "ssh-mldsa44-ed25519"),
            "an sk-ed25519 CA with a byte after its key" =>
            [
                .. SshWire.Ed25519(type: SK_ED25519),
                .. SshWire.Str("ssh:"),
                0,
            ],
            "an sk-ed25519 CA with no application" => SshWire.Ed25519(type: SK_ED25519),
            _ => null,
        };

        return authority is null ? null : new SshTestCertificate(authority).Blob(Signature());
    }

    private static byte[] Changes(string name, SshTestCertificate certificate)
    {
        return name switch
        {
            "an sk-ed25519 CA, a signature of only a type" => certificate.Blob(SshWire.Str(SK_ED25519)),
            "an sk-ed25519 CA, an empty signature" => certificate.Blob([]),
            "an sk-ed25519 CA, a signature type with a NUL byte inside" => certificate.Blob(SshWire.Str("sk\0ssh")),
            "an sk-ed25519 CA, a certificate type of 3" => certificate
                .With(field: SshTestCertificate.CertificateType, value: SshWire.U32(3))
                .Blob(Signature()),
            _ => throw SshWire.NoSuchReply(name),
        };
    }

    // Not a signature: three bytes where the 64-byte one should be, and no flags or counter
    private static byte[] Signature()
    {
        return [.. SshWire.Str(SK_ED25519), .. SshWire.Str([1, 2, 3])];
    }
}
