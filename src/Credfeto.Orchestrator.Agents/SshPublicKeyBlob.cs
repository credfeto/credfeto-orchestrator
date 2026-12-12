using System;

namespace Credfeto.Orchestrator.Agents;

// Judges one public key blob as OpenSSH 10.6p2's sshkey_from_blob does: the type is a C string (a NUL only as its last
// byte, and not part of the name), looked up exactly (SshKeyTypes); an unknown name is UNKNOWN_TYPE whatever follows,
// and a certificate type is judged by SshCertificate. A known plain type's key must read in full (ed25519: 32 bytes; a
// security key adds its application as a C string; ML-DSA-44 with ed25519: 1344 bytes; ECDSA: SshEcdsaKey; RSA:
// SshRsaKey) and nothing may follow it, else the blob is INVALID.
internal static class SshPublicKeyBlob
{
    private const int ED25519_PUBLIC_KEY_BYTES = 32;
    private const int MLDSA44_ED25519_PUBLIC_KEY_BYTES = 1312 + ED25519_PUBLIC_KEY_BYTES;

    public static SshKeyVerdict Judge(ReadOnlySpan<byte> blob)
    {
        ReadOnlySpan<byte> rest = blob;

        if (!SshWireReader.TryReadCString(data: ref rest, value: out ReadOnlySpan<byte> name))
        {
            return SshKeyVerdict.INVALID;
        }

        SshKeyType type = SshKeyTypes.Find(name);

        if (type != SshKeyType.UNKNOWN)
        {
            return TryReadKey(type: type, data: ref rest) && rest.IsEmpty ? SshKeyVerdict.VALID : SshKeyVerdict.INVALID;
        }

        SshKeyType certified = SshKeyTypes.FindCertified(name);

        return certified == SshKeyType.UNKNOWN
            ? SshKeyVerdict.UNKNOWN_TYPE
            : SshCertificate.Judge(blob: blob, certified: certified, rest: rest);
    }

    // The key's own fields, as the plain type's deserialize_public reads them (a certificate's and a CA's alike)
    public static bool TryReadKey(SshKeyType type, ref ReadOnlySpan<byte> data)
    {
        switch (type)
        {
            case SshKeyType.ED25519:
                return TryReadFixed(data: ref data, length: ED25519_PUBLIC_KEY_BYTES);
            case SshKeyType.ED25519_SK:
                return TryReadFixed(data: ref data, length: ED25519_PUBLIC_KEY_BYTES) && TryReadApplication(ref data);
            case SshKeyType.MLDSA44_ED25519:
                return TryReadFixed(data: ref data, length: MLDSA44_ED25519_PUBLIC_KEY_BYTES);
            case SshKeyType.ECDSA_P256:
                return SshEcdsaKey.TryRead(data: ref data, curve: SshEcdsaCurve.P256);
            case SshKeyType.ECDSA_P384:
                return SshEcdsaKey.TryRead(data: ref data, curve: SshEcdsaCurve.P384);
            case SshKeyType.ECDSA_P521:
                return SshEcdsaKey.TryRead(data: ref data, curve: SshEcdsaCurve.P521);
            case SshKeyType.ECDSA_SK_P256:
                return SshEcdsaKey.TryRead(data: ref data, curve: SshEcdsaCurve.P256) && TryReadApplication(ref data);
            case SshKeyType.RSA:
                return SshRsaKey.TryRead(ref data);
            default:
                throw new ArgumentOutOfRangeException(nameof(type), actualValue: type, message: "Not a plain key type");
        }
    }

    // A string of exactly the key's length; any bytes will do
    private static bool TryReadFixed(ref ReadOnlySpan<byte> data, int length)
    {
        return SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> key) && key.Length == length;
    }

    // A security key's application (such as "ssh:"): any C string, empty included
    private static bool TryReadApplication(ref ReadOnlySpan<byte> data)
    {
        return SshWireReader.TryReadCString(data: ref data, value: out _);
    }
}
