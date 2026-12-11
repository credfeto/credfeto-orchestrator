using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Credfeto.Orchestrator.Agents;

// What a security key signs, as OpenSSH 10.6p2's ssh_ed25519_sk_verify and ssh_ecdsa_sk_verify rebuild it: SHA-256 of
// the key's application (the C string's value), the signature's flags byte, its counter as a big-endian uint32 (the
// header), then the webauthn extensions (only for a webauthn signature; nothing otherwise) and the 32-byte message hash
internal static class SshSecurityKeyMessage
{
    private const int HASH_BYTES = 32;

    public static byte[] Header(ReadOnlySpan<byte> application, byte flags, uint counter)
    {
        byte[] header = new byte[HASH_BYTES + 1 + sizeof(uint)];

        SHA256.HashData(source: application, destination: header);
        header[HASH_BYTES] = flags;
        BinaryPrimitives.WriteUInt32BigEndian(destination: header.AsSpan(HASH_BYTES + 1), value: counter);

        return header;
    }
}
