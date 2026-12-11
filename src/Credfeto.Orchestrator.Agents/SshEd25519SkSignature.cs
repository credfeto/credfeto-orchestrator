using System;
using System.Security.Cryptography;

namespace Credfeto.Orchestrator.Agents;

// A security key ed25519 CA's signature as OpenSSH 10.6p2's ssh_ed25519_sk_verify reads it: the C string
// "sk-ssh-ed25519@openssh.com", a string of exactly 64 bytes, the flags byte and the counter (uint32), and nothing
// after them. The CA key is its 32 bytes and its application. The 64 bytes must be an ed25519 signature, verified as
// OpenSSL does (SshEd25519), over SshSecurityKeyMessage with SHA-256 of the certificate as the message hash; the
// flags are not checked.
internal static class SshEd25519SkSignature
{
    public static bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> signed)
    {
        if (
            !SshWireReader.TryReadString(data: ref key, value: out ReadOnlySpan<byte> publicKey)
            || !SshWireReader.TryReadCString(data: ref key, value: out ReadOnlySpan<byte> application)
            || !SshWireReader.TryReadCString(data: ref signature, value: out ReadOnlySpan<byte> type)
            || !type.SequenceEqual("sk-ssh-ed25519@openssh.com"u8)
            || !SshWireReader.TryReadString(data: ref signature, value: out ReadOnlySpan<byte> blob)
            || !SshWireReader.TryReadByte(data: ref signature, value: out byte flags)
            || !SshWireReader.TryReadUInt32(data: ref signature, value: out uint counter)
            || !signature.IsEmpty
            || blob.Length != SshEd25519.SignatureBytes
        )
        {
            return false;
        }

        byte[] message =
        [
            .. SshSecurityKeyMessage.Header(application: application, flags: flags, counter: counter),
            .. SHA256.HashData(signed),
        ];

        return SshEd25519.Verify(publicKey: publicKey, signature: blob, message: message);
    }
}
