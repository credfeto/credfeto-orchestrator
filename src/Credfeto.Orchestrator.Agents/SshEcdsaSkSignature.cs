using System;
using System.Buffers.Text;
using System.Security.Cryptography;

namespace Credfeto.Orchestrator.Agents;

// A security key ECDSA P-256 CA's signature as OpenSSH 10.6p2's ssh_ecdsa_sk_verify reads it: a C string that is
// "sk-ecdsa-sha2-nistp256@openssh.com", or one of the two webauthn names, then a string holding the mpints r and s
// and nothing after them, the flags byte and the counter (uint32); a webauthn signature then holds the origin (a C
// string), the clientData and the extensions (strings); nothing may follow. The CA key is its P-256 point and its
// application. The message hash is SHA-256 of the certificate, or for webauthn SHA-256 of the whole clientData once
// webauthn_check_prepare_hash accepts it: the origin holds no '"', the flags' AD bit (0x40) is clear, the ED bit
// (0x80) is set exactly when there are extensions, and the clientData starts with
// {"type":"webauthn.get","challenge":"<the certificate in unpadded base64url>","origin":"<origin>". r and s must
// then be an ECDSA signature by the CA, hashed with SHA-256 (SshEcdsaSignature.Holds), over the SshSecurityKeyMessage
// header, the extensions (webauthn only) and the message hash; the flags are not checked otherwise.
internal static class SshEcdsaSkSignature
{
    private const byte ATTESTED_DATA = 0x40;
    private const byte EXTENSION_DATA = 0x80;

    public static bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> signed)
    {
        if (
            !SshEcdsaKey.TryRead(data: ref key, curve: SshEcdsaCurve.P256, point: out ReadOnlySpan<byte> point)
            || !SshWireReader.TryReadCString(data: ref key, value: out ReadOnlySpan<byte> application)
            || !SshWireReader.TryReadCString(data: ref signature, value: out ReadOnlySpan<byte> type)
        )
        {
            return false;
        }

        bool webauthn =
            type.SequenceEqual("webauthn-sk-ecdsa-sha2-nistp256@openssh.com"u8)
            || type.SequenceEqual("webauthn-sk-ecdsa-sha2-nistp256-cert-v01@openssh.com"u8);

        if (
            !webauthn && !type.SequenceEqual("sk-ecdsa-sha2-nistp256@openssh.com"u8)
            || !SshWireReader.TryReadString(data: ref signature, value: out ReadOnlySpan<byte> numbers)
            || !SshWireReader.TryReadByte(data: ref signature, value: out byte flags)
            || !SshWireReader.TryReadUInt32(data: ref signature, value: out uint counter)
        )
        {
            return false;
        }

        byte[] header = SshSecurityKeyMessage.Header(application: application, flags: flags, counter: counter);

        return webauthn
            ? VerifyWebauthn(
                point: point,
                numbers: numbers,
                header: header,
                flags: flags,
                rest: signature,
                signed: signed
            )
            : signature.IsEmpty
                && SshEcdsaSignature.Holds(
                    curve: SshEcdsaCurve.P256,
                    point: point,
                    numbers: numbers,
                    message: [.. header, .. SHA256.HashData(signed)]
                );
    }

    // The webauthn fields after the counter, then what webauthn_check_prepare_hash accepts; the message hash is
    // SHA-256 of the whole clientData
    private static bool VerifyWebauthn(
        ReadOnlySpan<byte> point,
        ReadOnlySpan<byte> numbers,
        byte[] header,
        byte flags,
        ReadOnlySpan<byte> rest,
        ReadOnlySpan<byte> signed
    )
    {
        return SshWireReader.TryReadCString(data: ref rest, value: out ReadOnlySpan<byte> origin)
            && SshWireReader.TryReadString(data: ref rest, value: out ReadOnlySpan<byte> clientData)
            && SshWireReader.TryReadString(data: ref rest, value: out ReadOnlySpan<byte> extensions)
            && rest.IsEmpty
            && !origin.Contains((byte)'"')
            && (flags & ATTESTED_DATA) == 0
            && HasExtensionData(flags) != extensions.IsEmpty
            && clientData.StartsWith(Preamble(origin: origin, signed: signed))
            && SshEcdsaSignature.Holds(
                curve: SshEcdsaCurve.P256,
                point: point,
                numbers: numbers,
                message: [.. header, .. extensions, .. SHA256.HashData(clientData)]
            );
    }

    private static bool HasExtensionData(byte flags)
    {
        return (flags & EXTENSION_DATA) != 0;
    }

    // The clientData's start webauthn_check_prepare_hash expects: the challenge is the certificate in base64url
    // (- and _ for + and /) without padding, as sshbuf_dtourlb64 writes it
    private static byte[] Preamble(ReadOnlySpan<byte> origin, ReadOnlySpan<byte> signed)
    {
        return
        [
            .. "{\"type\":\"webauthn.get\",\"challenge\":\""u8,
            .. Base64Url.EncodeToUtf8(signed),
            .. "\",\"origin\":\""u8,
            .. origin,
            .. "\""u8,
        ];
    }
}
