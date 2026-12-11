using System;
using System.Security.Cryptography;

namespace Credfeto.Orchestrator.Agents;

// An ML-DSA-44 with ed25519 CA's signature as OpenSSH 10.6p2's ssh_mldsa44_ed25519_verify reads it: the C string
// "ssh-mldsa44-ed25519", then a string of exactly 2420 + 64 bytes, and nothing after them. The CA key is the 1312-byte
// ML-DSA-44 public key then the 32-byte ed25519 key. Both signatures are over M' (construct_m_prime, context empty):
// "CompositeAlgorithmSignatures2025" || "COMPSIG-MLDSA44-Ed25519-SHA512" || 0 (the context's length) ||
// SHA-512(certificate). The first 2420 bytes must be an ML-DSA-44 signature (FIPS 204, with the label as its
// context), checked by .NET's MLDsa, and the last 64 an ed25519 one, checked as OpenSSL does (SshEd25519); both must
// hold. Where the platform has no ML-DSA (OpenSSL before 3.5), only a failing ed25519 half decides: the answer is null
// (unjudged) when the ed25519 half holds and the ML-DSA half cannot be checked.
internal static class SshMlDsaEd25519Signature
{
    private const int MLDSA44_PUBLIC_KEY_BYTES = 1312;
    private const int MLDSA44_SIGNATURE_BYTES = 2420;

    private static ReadOnlySpan<byte> Prefix => "CompositeAlgorithmSignatures2025"u8;

    private static ReadOnlySpan<byte> Label => "COMPSIG-MLDSA44-Ed25519-SHA512"u8;

    public static bool? Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> signed)
    {
        if (
            !SshWireReader.TryReadString(data: ref key, value: out ReadOnlySpan<byte> publicKey)
            || !SshWireReader.TryReadCString(data: ref signature, value: out ReadOnlySpan<byte> type)
            || !type.SequenceEqual("ssh-mldsa44-ed25519"u8)
            || !SshWireReader.TryReadString(data: ref signature, value: out ReadOnlySpan<byte> blob)
            || !signature.IsEmpty
            || blob.Length != MLDSA44_SIGNATURE_BYTES + SshEd25519.SignatureBytes
        )
        {
            return false;
        }

        byte[] message = [.. Prefix, .. Label, 0, .. SHA512.HashData(signed)];

        if (
            !SshEd25519.Verify(
                publicKey: publicKey[MLDSA44_PUBLIC_KEY_BYTES..],
                signature: blob[MLDSA44_SIGNATURE_BYTES..],
                message: message
            )
        )
        {
            return false;
        }

        return MLDsa.IsSupported
            ? VerifyMlDsa(
                publicKey: publicKey[..MLDSA44_PUBLIC_KEY_BYTES],
                signature: blob[..MLDSA44_SIGNATURE_BYTES],
                message: message
            )
            : null;
    }

    // Every 1312 bytes encode an ML-DSA-44 key, so the import should not fail; if the platform's ML-DSA fails anyway,
    // the signature is left unjudged rather than guessed
    private static bool? VerifyMlDsa(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature, byte[] message)
    {
        try
        {
            using MLDsa key = MLDsa.ImportMLDsaPublicKey(algorithm: MLDsaAlgorithm.MLDsa44, source: publicKey);

            return key.VerifyData(data: message, signature: signature, context: Label);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
