using System;

namespace Credfeto.Orchestrator.Agents;

// An ed25519 CA's signature as OpenSSH 10.6p2's ssh_ed25519_verify reads it: the C string "ssh-ed25519", then a
// string of exactly 64 bytes, and nothing after them; the signature itself is verified as OpenSSL does (SshEd25519)
internal static class SshEd25519Signature
{
    public static bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> signed)
    {
        return SshWireReader.TryReadString(data: ref key, value: out ReadOnlySpan<byte> publicKey)
            && SshWireReader.TryReadCString(data: ref signature, value: out ReadOnlySpan<byte> type)
            && type.SequenceEqual("ssh-ed25519"u8)
            && SshWireReader.TryReadString(data: ref signature, value: out ReadOnlySpan<byte> blob)
            && signature.IsEmpty
            && blob.Length == SshEd25519.SignatureBytes
            && SshEd25519.Verify(publicKey: publicKey, signature: blob, message: signed);
    }
}
