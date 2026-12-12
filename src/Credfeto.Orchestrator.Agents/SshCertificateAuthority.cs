using System;

namespace Credfeto.Orchestrator.Agents;

// A certificate's CA key as cert_parse reads it (sshkey_from_blob_internal with certificates not allowed): a C string
// naming a plain key type (a certificate type or an unknown name fails), that type's key fields, and nothing after
// them. Its signature over the certificate is checked as sshkey_verify checks it, with no algorithm asked for: an
// ed25519 CA by SshEd25519Signature, a security key ed25519 CA by SshEd25519SkSignature, an ML-DSA-44 with ed25519 CA
// by SshMlDsaEd25519Signature, an ECDSA CA by SshEcdsaSignature, a security key ECDSA CA (sk- or webauthn-sk-) by
// SshEcdsaSkSignature, an RSA CA by SshRsaSignature. Only an ML-DSA-44 with ed25519 signature on a platform without
// ML-DSA can be left unjudged.
internal static class SshCertificateAuthority
{
    // The type and the key's fields, after the type name
    public static bool TryRead(ReadOnlySpan<byte> authority, out SshKeyType type, out ReadOnlySpan<byte> key)
    {
        type = SshKeyType.UNKNOWN;
        key = default;

        if (!SshWireReader.TryReadCString(data: ref authority, value: out ReadOnlySpan<byte> name))
        {
            return false;
        }

        type = SshKeyTypes.Find(name);
        key = authority;

        return type != SshKeyType.UNKNOWN
            && SshPublicKeyBlob.TryReadKey(type: type, data: ref authority)
            && authority.IsEmpty;
    }

    public static SshKeyVerdict Verify(
        SshKeyType type,
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> signed
    )
    {
        bool? verified = type switch
        {
            SshKeyType.ED25519 => SshEd25519Signature.Verify(key: key, signature: signature, signed: signed),
            SshKeyType.ED25519_SK => SshEd25519SkSignature.Verify(key: key, signature: signature, signed: signed),
            SshKeyType.MLDSA44_ED25519 => SshMlDsaEd25519Signature.Verify(
                key: key,
                signature: signature,
                signed: signed
            ),
            SshKeyType.ECDSA_P256 or SshKeyType.ECDSA_P384 or SshKeyType.ECDSA_P521 => SshEcdsaSignature.Verify(
                curve: Curve(type),
                key: key,
                signature: signature,
                signed: signed
            ),
            SshKeyType.ECDSA_SK_P256 => SshEcdsaSkSignature.Verify(key: key, signature: signature, signed: signed),
            SshKeyType.RSA => SshRsaSignature.Verify(key: key, signature: signature, signed: signed),
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                actualValue: type,
                message: "Not a plain key type"
            ),
        };

        return verified switch
        {
            null => SshKeyVerdict.UNJUDGED_CERTIFICATE,
            true => SshKeyVerdict.VALID,
            false => SshKeyVerdict.INVALID,
        };
    }

    private static SshEcdsaCurve Curve(SshKeyType type)
    {
        return type switch
        {
            SshKeyType.ECDSA_P256 => SshEcdsaCurve.P256,
            SshKeyType.ECDSA_P384 => SshEcdsaCurve.P384,
            _ => SshEcdsaCurve.P521,
        };
    }
}
