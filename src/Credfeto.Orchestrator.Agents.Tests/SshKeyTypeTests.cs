using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// The key types other than plain ed25519 and RSA, and the type names, as ssh-add -l from OpenSSH 10.6p2 judges them
public sealed class SshKeyTypeTests : TestBase
{
    private const string SMALLEST_X =
        "04"
        + "0000000000000000000000000000000000000000000000000000000000000000"
        + "66485c780e2f83d72433bd5d84a06bb6541c2af31dae871728bf856a174f93f4";

    [Theory]
    [InlineData("an ECDSA P-256 key")]
    [InlineData("an ECDSA P-384 key")]
    [InlineData("an ECDSA P-521 key")]
    [InlineData("an ECDSA key with its curve name ending in a NUL byte")]
    [InlineData("an ECDSA point with the smallest x on P-256")]
    [InlineData("an sk-ecdsa key")]
    [InlineData("a webauthn key with an empty application")]
    [InlineData("an sk-ed25519 key")]
    [InlineData("an mldsa44-ed25519 key")]
    [InlineData("an unknown type")]
    [InlineData("a short name")]
    [InlineData("an empty type")]
    [InlineData("a type ending in a NUL byte")]
    [InlineData("an unknown key, then an ed25519 key")]
    [InlineData("2048 unknown keys")]
    public static void AKeySshAddReadsOrSkipsHasKeys(string reply)
    {
        Assert.Equal(expected: SshKeyState.KEYS, actual: SshIdentitiesAnswer.Judge(Reply(reply)));
    }

    [Theory]
    [InlineData("an ECDSA point off the curve")]
    [InlineData("an ECDSA point with x = p")]
    [InlineData("an ECDSA point with x + p")]
    [InlineData("a compressed ECDSA point")]
    [InlineData("an ECDSA point in hybrid form")]
    [InlineData("an ECDSA point of the wrong curve's length")]
    [InlineData("an ECDSA point of length 0")]
    [InlineData("an ECDSA key named for another curve")]
    [InlineData("an ECDSA curve name with a NUL byte inside")]
    [InlineData("an ECDSA key with a byte after it")]
    [InlineData("an sk-ecdsa key with no application")]
    [InlineData("an sk-ed25519 key with an application with a NUL byte inside")]
    [InlineData("an mldsa44-ed25519 key of 1343 bytes")]
    [InlineData("an mldsa44-ed25519 key of 1345 bytes")]
    [InlineData("a type with a NUL byte inside")]
    [InlineData("a type ending in two NUL bytes")]
    [InlineData("an unknown key with a NUL byte inside its comment")]
    [InlineData("an unknown key, then a bad key")]
    public static void AKeySshAddRejectsHasNoKeys(string reply)
    {
        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(Reply(reply)));
    }

    private static byte[] Reply(string name)
    {
        return Ecdsa(name)
            ?? EcdsaPoints(name)
            ?? Others(name)
            ?? TypeNames(name)
            ?? throw new ArgumentOutOfRangeException(
                paramName: nameof(name),
                actualValue: name,
                message: "No such reply"
            );
    }

    private static byte[] One(byte[] blob)
    {
        return SshWire.Answer(1, SshWire.Entry(blob));
    }

    private static byte[]? Ecdsa(string name)
    {
        return name switch
        {
            "an ECDSA P-256 key" => One(SshWire.Ecdsa(256)),
            "an ECDSA P-384 key" => One(SshWire.Ecdsa(384)),
            "an ECDSA P-521 key" => One(SshWire.Ecdsa(521)),
            "an ECDSA key with its curve name ending in a NUL byte" => One(SshWire.Ecdsa(curve: "nistp256\0")),
            "an ECDSA key named for another curve" => One(SshWire.Ecdsa(curve: "nistp384")),
            "an ECDSA curve name with a NUL byte inside" => One(SshWire.Ecdsa(curve: "nist\0p256")),
            "an ECDSA key with a byte after it" => One([.. SshWire.Ecdsa(), 0]),
            "an sk-ecdsa key" => One([
                .. SshWire.Ecdsa(type: "sk-ecdsa-sha2-nistp256@openssh.com"),
                .. SshWire.Str("ssh:"),
            ]),
            "a webauthn key with an empty application" => One([
                .. SshWire.Ecdsa(type: "webauthn-sk-ecdsa-sha2-nistp256@openssh.com"),
                .. SshWire.Str(string.Empty),
            ]),
            "an sk-ecdsa key with no application" => One(SshWire.Ecdsa(type: "sk-ecdsa-sha2-nistp256@openssh.com")),
            _ => null,
        };
    }

    private static byte[]? EcdsaPoints(string name)
    {
        byte[] g = SshWire.Generator(256);

        return name switch
        {
            "an ECDSA point with the smallest x on P-256" => One(SshWire.Ecdsa(point: SmallestX())),
            "an ECDSA point off the curve" => One(SshWire.Ecdsa(point: [.. g[..^1], (byte)(g[^1] ^ 1)])),
            "an ECDSA point with x = p" => One(SshWire.Ecdsa(point: [.. g[..1], .. P256Prime(), .. g[33..]])),
            "an ECDSA point with x + p" => One(SshWire.Ecdsa(point: SmallestXPlusP())),
            "a compressed ECDSA point" => One(SshWire.Ecdsa(point: [2, .. g[1..33]])),
            "an ECDSA point in hybrid form" => One(SshWire.Ecdsa(point: [6, .. g[1..]])),
            "an ECDSA point of the wrong curve's length" => One(SshWire.Ecdsa(point: SshWire.Generator(384))),
            "an ECDSA point of length 0" => One(SshWire.Ecdsa(point: [])),
            _ => null,
        };
    }

    private static byte[]? Others(string name)
    {
        byte[] ed25519 = SshWire.Ed25519();

        return name switch
        {
            "an sk-ed25519 key" => One([
                .. SshWire.Ed25519(type: "sk-ssh-ed25519@openssh.com"),
                .. SshWire.Str("ssh:"),
            ]),
            "an sk-ed25519 key with an application with a NUL byte inside" => One([
                .. SshWire.Ed25519(type: "sk-ssh-ed25519@openssh.com"),
                .. SshWire.Str("ss\0h:"),
            ]),
            "an mldsa44-ed25519 key" => One(SshWire.Ed25519(keyBytes: 1344, type: "ssh-mldsa44-ed25519")),
            "an mldsa44-ed25519 key of 1343 bytes" => One(SshWire.Ed25519(keyBytes: 1343, type: "ssh-mldsa44-ed25519")),
            "an mldsa44-ed25519 key of 1345 bytes" => One(SshWire.Ed25519(keyBytes: 1345, type: "ssh-mldsa44-ed25519")),
            "an unknown key, then an ed25519 key" => SshWire.Answer(
                2,
                SshWire.Entry(SshWire.Ed25519(type: "unknown@example.com")),
                SshWire.Entry(ed25519)
            ),
            "an unknown key, then a bad key" => SshWire.Answer(
                2,
                SshWire.Entry(SshWire.Ed25519(type: "unknown@example.com")),
                SshWire.Entry(SshWire.Ed25519(keyBytes: 31))
            ),
            "an unknown key with a NUL byte inside its comment" => SshWire.Answer(
                1,
                SshWire.Entry(blob: SshWire.Ed25519(type: "unknown@example.com"), comment: [0x61, 0, 0x62])
            ),
            "2048 unknown keys" => SshWire.Answer(2048, [.. Repeat(SshWire.Entry(SshWire.Str("x")), 2048)]),
            _ => null,
        };
    }

    private static byte[]? TypeNames(string name)
    {
        return name switch
        {
            "an unknown type" => One(SshWire.Ed25519(type: "unknown@example.com")),
            "a short name" => One(SshWire.Ed25519(type: "ED25519")),
            "an empty type" => One(SshWire.Ed25519(type: string.Empty)),
            "a type ending in a NUL byte" => One(SshWire.Ed25519(type: "ssh-ed25519\0")),
            "a type with a NUL byte inside" => One(SshWire.Ed25519(type: "ssh-ed\025519")),
            "a type ending in two NUL bytes" => One(SshWire.Ed25519(type: "ssh-ed25519\0\0")),
            _ => null,
        };
    }

    private static byte[][] Repeat(byte[] entry, int count)
    {
        byte[][] entries = new byte[count][];
        Array.Fill(array: entries, value: entry);

        return entries;
    }

    private static byte[] P256Prime()
    {
        return Convert.FromHexString("ffffffff00000001000000000000000000000000ffffffffffffffffffffffff");
    }

    // The point with the smallest x on P-256 (x = 0), and the same point with p added to x
    private static byte[] SmallestX()
    {
        return Convert.FromHexString(SMALLEST_X);
    }

    private static byte[] SmallestXPlusP()
    {
        byte[] point = SmallestX();
        P256Prime().CopyTo(point.AsSpan(1));

        return point;
    }
}
