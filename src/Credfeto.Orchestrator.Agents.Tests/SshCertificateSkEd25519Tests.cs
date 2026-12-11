using System.Security.Cryptography;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Certificates from security key ed25519 CAs as ssh-add -l from OpenSSH 10.6p2 (ssh_ed25519_sk_verify) checks them:
// the token signs SHA-256(application) || flags || counter || SHA-256(certificate) with ed25519. The expected answers
// were checked against the real ssh-add serving the same certificates from a fake agent.
public sealed class SshCertificateSkEd25519Tests : TestBase
{
    private const byte FLAGS = 0x01;
    private const uint COUNTER = 7;

    [Theory]
    [InlineData("a signature")]
    [InlineData("flags of 0xff")]
    [InlineData("a counter of 0xffffffff")]
    [InlineData("an empty application")]
    [InlineData("an application ending in a NUL byte")]
    [InlineData("a signature type ending in a NUL byte")]
    public static void ASignatureSshAddAcceptsHasKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    [Theory]
    [InlineData("a signature over another application")]
    [InlineData("a signature over the application with its NUL byte")]
    [InlineData("a signature with other flags")]
    [InlineData("a signature with another counter")]
    [InlineData("a signature over another key id")]
    [InlineData("a plain ed25519 signature over the certificate")]
    [InlineData("a signature typed ssh-ed25519")]
    [InlineData("a signature typed as the certificate type")]
    [InlineData("a signature of 63 bytes")]
    [InlineData("a signature of 65 bytes")]
    [InlineData("no counter")]
    [InlineData("no flags")]
    [InlineData("a byte after the counter")]
    [InlineData("a signature with a bit of R flipped")]
    public static void ASignatureSshAddRejectsHasNoKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    private static byte[] Reply(string name)
    {
        using SshTestSecurityKeyCa ca = new();
        byte[] application = name switch
        {
            "an empty application" => [],
            "an application ending in a NUL byte" => "ssh:\0"u8.ToArray(),
            _ => "ssh:"u8.ToArray(),
        };
        SshTestCertificate certificate = new(ca.Ed25519Key(application));
        byte[] signed = certificate.Signed();

        byte[] signature = Signatures(ca: ca, name: name, signed: signed)
            ?? Wrappings(ca: ca, name: name, signed: signed)
            ?? throw SshWire.NoSuchReply(name);

        return SshWire.One(certificate.Blob(signature));
    }

    // A good wrapping of signatures over various messages
    private static byte[]? Signatures(SshTestSecurityKeyCa ca, string name, byte[] signed)
    {
        byte[] hash = SHA256.HashData(signed);

        (string Application, byte Flags, uint Counter, byte[] Hash)? signing = name switch
        {
            "a signature" or "an application ending in a NUL byte" => ("ssh:", FLAGS, COUNTER, hash),
            "flags of 0xff" => ("ssh:", 0xff, COUNTER, hash),
            "a counter of 0xffffffff" => ("ssh:", FLAGS, uint.MaxValue, hash),
            "an empty application" => ("", FLAGS, COUNTER, hash),
            "a signature over another application" => ("ssh:x", FLAGS, COUNTER, hash),
            "a signature over the application with its NUL byte" => ("ssh:\0", FLAGS, COUNTER, hash),
            _ => null,
        };

        if (signing is not { } message)
        {
            return null;
        }

        byte[] blob = ca.SignEd25519(
            SshTestSecurityKeyCa.Message(
                application: message.Application,
                flags: message.Flags,
                counter: message.Counter,
                extensions: [],
                messageHash: message.Hash
            )
        );

        return Wrapped(blob: blob, flags: message.Flags, counter: message.Counter);
    }

    // The signature over the usual message, wrapped otherwise
    private static byte[]? Wrappings(SshTestSecurityKeyCa ca, string name, byte[] signed)
    {
        byte[] blob = ca.SignEd25519(Message(signed));
        byte[] start = [.. SshWire.Str(SshTestSecurityKeyCa.Ed25519Type), .. SshWire.Str(blob)];

        return name switch
        {
            "a signature type ending in a NUL byte" => Wrapped(
                blob: blob,
                flags: FLAGS,
                counter: COUNTER,
                type: SshTestSecurityKeyCa.Ed25519Type + "\0"
            ),
            "a signature typed ssh-ed25519" => Wrapped(blob: blob, flags: FLAGS, counter: COUNTER, type: "ssh-ed25519"),
            "a signature typed as the certificate type" => Wrapped(
                blob: blob,
                flags: FLAGS,
                counter: COUNTER,
                type: "sk-ssh-ed25519-cert-v01@openssh.com"
            ),
            "a signature with other flags" => Wrapped(blob: blob, flags: FLAGS | 0x04, counter: COUNTER),
            "a signature with another counter" => Wrapped(blob: blob, flags: FLAGS, counter: COUNTER + 1),
            "a signature of 63 bytes" => Wrapped(blob: blob[..63], flags: FLAGS, counter: COUNTER),
            "a signature of 65 bytes" => Wrapped(blob: [.. blob, 0], flags: FLAGS, counter: COUNTER),
            "no counter" => [.. start, FLAGS],
            "no flags" => start,
            "a byte after the counter" => [.. start, FLAGS, .. SshWire.U32(COUNTER), 0],
            _ => Others(ca: ca, name: name, signed: signed, blob: blob),
        };
    }

    // A signature over something else, or changed
    private static byte[]? Others(SshTestSecurityKeyCa ca, string name, byte[] signed, byte[] blob)
    {
        byte[]? other = name switch
        {
            "a signature over another key id" => ca.SignEd25519(Message([.. signed, 0])),
            "a plain ed25519 signature over the certificate" => ca.SignEd25519(signed),
            "a signature with a bit of R flipped" => [(byte)(blob[0] ^ 1), .. blob[1..]],
            _ => null,
        };

        return other is null ? null : Wrapped(blob: other, flags: FLAGS, counter: COUNTER);
    }

    // The usual message over the signed bytes given
    private static byte[] Message(byte[] signed)
    {
        return SshTestSecurityKeyCa.Message(
            application: "ssh:",
            flags: FLAGS,
            counter: COUNTER,
            extensions: [],
            messageHash: SHA256.HashData(signed)
        );
    }

    private static byte[] Wrapped(byte[] blob, byte flags, uint counter, string type = SshTestSecurityKeyCa.Ed25519Type)
    {
        return [.. SshWire.Str(type), .. SshWire.Str(blob), flags, .. SshWire.U32(counter)];
    }
}
