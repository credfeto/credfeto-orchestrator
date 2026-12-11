using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Certificates from security key ECDSA P-256 CAs as ssh-add -l from OpenSSH 10.6p2 (ssh_ecdsa_sk_verify, and
// webauthn_check_prepare_hash for webauthn signatures) checks them, each signed by a CA key .NET makes: the token signs
// SHA-256(application) || flags || counter || extensions (webauthn only) || the message hash, which is SHA-256 of the
// certificate, or for webauthn of the clientData that must start with the challenge (the certificate in unpadded
// base64url) and the origin. The expected answers were checked against the real ssh-add serving the same shapes from
// a fake agent.
public sealed class SshCertificateSkEcdsaTests : TestBase
{
    private const string ORIGIN = "https://example.com";
    private const byte USER_PRESENT = 0x01;
    private const byte ATTESTED_DATA = 0x40;
    private const byte EXTENSION_DATA = 0x80;
    private const uint COUNTER = 7;

    [Theory]
    [InlineData("a signature")]
    [InlineData("n - s")]
    [InlineData("flags with the AD and ED bits, not webauthn")]
    [InlineData("an empty application")]
    [InlineData("a CA typed webauthn")]
    [InlineData("webauthn")]
    [InlineData("webauthn typed as the certificate type")]
    [InlineData("webauthn from a CA typed webauthn")]
    [InlineData("webauthn with clientData of exactly the preamble")]
    [InlineData("webauthn with crossOrigin after the preamble")]
    [InlineData("webauthn with extensions and the ED bit")]
    [InlineData("webauthn with an empty origin")]
    [InlineData("webauthn with an origin ending in a NUL byte")]
    [InlineData("webauthn with no flags")]
    public static void ASignatureSshAddAcceptsHasKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    [Theory]
    [InlineData("a signature typed ecdsa-sha2-nistp256")]
    [InlineData("a signature typed as the certificate type")]
    [InlineData("s + n")]
    [InlineData("a byte after s")]
    [InlineData("no counter")]
    [InlineData("a byte after the counter")]
    [InlineData("another counter")]
    [InlineData("a signature over another application")]
    [InlineData("a plain ECDSA signature over the certificate")]
    [InlineData("a plain signature with webauthn fields")]
    [InlineData("webauthn with no extensions field")]
    [InlineData("webauthn with a byte after the extensions")]
    [InlineData("webauthn with a quote in the origin")]
    [InlineData("webauthn with an origin with a NUL byte inside")]
    [InlineData("webauthn with the AD bit")]
    [InlineData("webauthn with extensions but not the ED bit")]
    [InlineData("webauthn with the ED bit but no extensions")]
    [InlineData("webauthn with clientData one byte short of the preamble")]
    [InlineData("webauthn with a padded challenge")]
    [InlineData("webauthn with a challenge in standard base64")]
    [InlineData("webauthn with a challenge over another key id")]
    [InlineData("webauthn with clientData for another origin")]
    [InlineData("webauthn signed over the certificate's hash")]
    [InlineData("webauthn signed without its extensions")]
    public static void ASignatureSshAddRejectsHasNoKeys(string name)
    {
        Assert.Equal(expected: SshKeyState.NO_KEYS, actual: SshIdentitiesAnswer.Judge(Reply(name)));
    }

    private static byte[] Reply(string name)
    {
        using SshTestSecurityKeyCa ca = new();
        string application = StringComparer.Ordinal.Equals(x: name, y: "an empty application") ? string.Empty : "ssh:";
        string caType = name.Contains("a CA typed webauthn", StringComparison.Ordinal)
            ? SshTestSecurityKeyCa.WebauthnType
            : SshTestSecurityKeyCa.EcdsaType;
        SshTestCertificate certificate = KeyIdFor(
            name: name,
            certificate: new(ca.EcdsaKey(application: Encoding.UTF8.GetBytes(application), type: caType))
        );
        byte[] signed = certificate.Signed();

        byte[] signature = name.StartsWith("webauthn", StringComparison.Ordinal)
            ? Webauthn(ca: ca, name: name, signed: signed)
            : Plain(ca: ca, name: name, signed: signed, application: application);

        return SshWire.One(certificate.Blob(signature));
    }

    // A key id that makes the certificate's base64 padded, or hold a + or /, for the cases that need one
    private static SshTestCertificate KeyIdFor(string name, SshTestCertificate certificate)
    {
        Func<string, bool>? wanted = name switch
        {
            "webauthn with a padded challenge" => base64 => base64[^1] == '=',
            "webauthn with a challenge in standard base64" => base64 =>
                base64.Contains('+', StringComparison.Ordinal) || base64.Contains('/', StringComparison.Ordinal),
            _ => null,
        };

        if (wanted is null)
        {
            return certificate;
        }

        return Enumerable
            .Range(start: 0, count: 1000)
            .Select(index =>
                certificate.With(field: SshTestCertificate.KeyId, value: SshWire.Str("id" + new string('x', index)))
            )
            .First(candidate => wanted(Convert.ToBase64String(candidate.Signed())));
    }

    private static byte[] Plain(SshTestSecurityKeyCa ca, string name, byte[] signed, string application)
    {
        byte flags = StringComparer.Ordinal.Equals(x: name, y: "flags with the AD and ED bits, not webauthn")
            ? (byte)(USER_PRESENT | ATTESTED_DATA | EXTENSION_DATA)
            : USER_PRESENT;
        byte[] message = SshTestSecurityKeyCa.Message(
            application: StringComparer.Ordinal.Equals(x: name, y: "a signature over another application")
                ? "ssh:x"
                : application,
            flags: flags,
            counter: COUNTER,
            extensions: [],
            messageHash: SHA256.HashData(signed)
        );
        byte[] numbers = name switch
        {
            "n - s" => ca.SignEcdsa(message: message, changeS: s => ca.Order - s),
            "s + n" => ca.SignEcdsa(message: message, changeS: s => s + ca.Order),
            "a byte after s" => [.. ca.SignEcdsa(message), 0],
            "a plain ECDSA signature over the certificate" => ca.SignEcdsa(signed),
            _ => ca.SignEcdsa(message),
        };
        string type = name switch
        {
            "a signature typed ecdsa-sha2-nistp256" => "ecdsa-sha2-nistp256",
            "a signature typed as the certificate type" => "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
            _ => SshTestSecurityKeyCa.EcdsaType,
        };
        byte[] start = [.. SshWire.Str(type), .. SshWire.Str(numbers), flags];

        return name switch
        {
            "no counter" => start,
            "a byte after the counter" => [.. start, .. SshWire.U32(COUNTER), 0],
            "another counter" => [.. start, .. SshWire.U32(COUNTER + 1)],
            "a plain signature with webauthn fields" =>
            [
                .. start,
                .. SshWire.U32(COUNTER),
                .. SshWire.Str(ORIGIN),
                .. SshWire.Str(Preamble(signed: signed, origin: ORIGIN) + "}"),
                .. SshWire.Str([]),
            ],
            _ => [.. start, .. SshWire.U32(COUNTER)],
        };
    }

    private static byte[] Webauthn(SshTestSecurityKeyCa ca, string name, byte[] signed)
    {
        WebauthnSignature signature = Shape(name: name, signed: signed);
        byte[] clientData = Encoding.UTF8.GetBytes(signature.ClientData);
        byte[] message = SshTestSecurityKeyCa.Message(
            application: "ssh:",
            flags: signature.Flags,
            counter: COUNTER,
            extensions: signature.SignedExtensions ?? signature.Extensions,
            messageHash: SHA256.HashData(signature.HashOfCertificate ? signed : clientData)
        );
        byte[] fields =
        [
            .. SshWire.Str(signature.Type),
            .. SshWire.Str(ca.SignEcdsa(message)),
            signature.Flags,
            .. SshWire.U32(COUNTER),
            .. SshWire.Str(signature.OriginField ?? signature.Origin),
            .. SshWire.Str(clientData),
        ];

        return name switch
        {
            "webauthn with no extensions field" => fields,
            "webauthn with a byte after the extensions" => [.. fields, .. SshWire.Str(signature.Extensions), 0],
            _ => [.. fields, .. SshWire.Str(signature.Extensions)],
        };
    }

    // How each webauthn case differs from a good signature
    private static WebauthnSignature Shape(string name, byte[] signed)
    {
        string preamble = Preamble(signed: signed, origin: ORIGIN);
        WebauthnSignature good = new() { ClientData = preamble + "}" };

        return name switch
        {
            "webauthn typed as the certificate type" => good with
            {
                Type = "webauthn-sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
            },
            "webauthn with clientData of exactly the preamble" => good with { ClientData = preamble },
            "webauthn with crossOrigin after the preamble" => good with
            {
                ClientData = preamble + ",\"crossOrigin\":false}",
            },
            "webauthn with extensions and the ED bit" => good with
            {
                Flags = USER_PRESENT | EXTENSION_DATA,
                Extensions = [0xa0],
            },
            "webauthn with an empty origin" => Origin(signed: signed, origin: string.Empty),
            "webauthn with an origin ending in a NUL byte" => good with { OriginField = ORIGIN + "\0" },
            "webauthn with no flags" => good with { Flags = 0 },
            "webauthn with a quote in the origin" => Origin(signed: signed, origin: "https://exa\"mple.com"),
            "webauthn with an origin with a NUL byte inside" => good with { OriginField = "https://ex\0ample.com" },
            "webauthn with the AD bit" => good with { Flags = USER_PRESENT | ATTESTED_DATA },
            "webauthn with extensions but not the ED bit" => good with { Extensions = [0xa0] },
            "webauthn with the ED bit but no extensions" => good with { Flags = USER_PRESENT | EXTENSION_DATA },
            "webauthn with clientData one byte short of the preamble" => good with { ClientData = preamble[..^1] },
            "webauthn with a padded challenge" => good with
            {
                ClientData = Preamble(signed: signed, origin: ORIGIN, padded: true) + "}",
            },
            "webauthn with a challenge in standard base64" => good with
            {
                ClientData = Preamble(signed: signed, origin: ORIGIN, standard: true) + "}",
            },
            "webauthn with a challenge over another key id" => good with
            {
                ClientData = Preamble(signed: [.. signed, 0], origin: ORIGIN) + "}",
            },
            "webauthn with clientData for another origin" => good with
            {
                ClientData = Preamble(signed: signed, origin: "https://example.org") + "}",
            },
            "webauthn signed over the certificate's hash" => good with { HashOfCertificate = true },
            "webauthn signed without its extensions" => good with
            {
                Flags = USER_PRESENT | EXTENSION_DATA,
                Extensions = [0xa0],
                SignedExtensions = [],
            },
            _ => good,
        };
    }

    private static WebauthnSignature Origin(byte[] signed, string origin)
    {
        return new() { Origin = origin, ClientData = Preamble(signed: signed, origin: origin) + "}" };
    }

    // {"type":"webauthn.get","challenge":"<base64url, unpadded>","origin":"<origin>"
    private static string Preamble(byte[] signed, string origin, bool padded = false, bool standard = false)
    {
        string challenge = Convert.ToBase64String(signed);

        if (!padded)
        {
            challenge = challenge.TrimEnd('=');
        }

        if (!standard)
        {
            challenge = challenge.Replace(oldChar: '+', newChar: '-').Replace(oldChar: '/', newChar: '_');
        }

        return "{\"type\":\"webauthn.get\",\"challenge\":\"" + challenge + "\",\"origin\":\"" + origin + "\"";
    }

    [DebuggerDisplay("Type={Type}, Flags={Flags}, ClientData={ClientData}")]
    private sealed record WebauthnSignature
    {
        public string Type { get; init; } = SshTestSecurityKeyCa.WebauthnType;

        public string Origin { get; init; } = ORIGIN;

        // The origin as the signature holds it, when it is not the origin the clientData names
        public string? OriginField { get; init; }

        public byte Flags { get; init; } = USER_PRESENT;

        public byte[] Extensions { get; init; } = [];

        // The extensions the token signed, when they are not the ones the signature holds
        public byte[]? SignedExtensions { get; init; }

        public string ClientData { get; init; } = string.Empty;

        // The token signed SHA-256 of the certificate rather than of the clientData
        public bool HashOfCertificate { get; init; }
    }
}
