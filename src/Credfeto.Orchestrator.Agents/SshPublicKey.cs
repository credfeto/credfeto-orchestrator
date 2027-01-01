using System;
using System.Diagnostics.CodeAnalysis;

namespace Credfeto.Orchestrator.Agents;

// A public key blob as sshkey_from_blob reads one (certificates allowed): one SshPublicKeyBlob judges VALID, with the
// key's fields (SshKeyFields) and, for a certificate, the whole blob and its valid-before time. A blob it judges any
// other way (an ML-DSA-44 with ed25519 CA's signature this platform cannot check included) is not read.
internal sealed class SshPublicKey
{
    private readonly byte[]? _certificate;

    private SshPublicKey(SshKeyFields fields, byte[]? certificate, ulong validBefore)
    {
        this.Fields = fields;
        this._certificate = certificate;
        this.ValidBefore = validBefore;
    }

    public SshKeyFields Fields { get; }

    public bool IsCertificate => this._certificate is not null;

    public ReadOnlySpan<byte> Certificate => this._certificate;

    public ulong ValidBefore { get; }

    public static bool TryRead(ReadOnlySpan<byte> blob, [NotNullWhen(true)] out SshPublicKey? key)
    {
        key = null;

        if (SshPublicKeyBlob.Judge(blob) != SshKeyVerdict.VALID)
        {
            return false;
        }

        ReadOnlySpan<byte> rest = blob;

        if (!SshWireReader.TryReadCString(data: ref rest, value: out ReadOnlySpan<byte> name))
        {
            return false;
        }

        SshKeyType type = SshKeyTypes.Find(name);

        if (type != SshKeyType.UNKNOWN)
        {
            if (!TryReadFields(type: type, data: ref rest, fields: out SshKeyFields? plain))
            {
                return false;
            }

            key = new(fields: plain, certificate: null, validBefore: 0);

            return true;
        }

        type = SshKeyTypes.FindCertified(name);

        if (
            !SshWireReader.TryReadString(data: ref rest, value: out _)
            || !TryReadFields(type: type, data: ref rest, fields: out SshKeyFields? certified)
            || !TryReadValidBefore(data: rest, validBefore: out ulong validBefore)
        )
        {
            return false;
        }

        key = new(fields: certified, certificate: blob.ToArray(), validBefore: validBefore);

        return true;
    }

    // The fields in a public blob's order (RSA: the exponent first; a security key's application after the key)
    public static bool TryReadFields(
        SshKeyType type,
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out SshKeyFields? fields
    )
    {
        fields = null;

        switch (type)
        {
            case SshKeyType.ED25519:
            case SshKeyType.ED25519_SK:
                return TryReadEd25519(type: type, data: ref data, fields: out fields);

            case SshKeyType.MLDSA44_ED25519:
            {
                if (!SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> key))
                {
                    return false;
                }

                fields = SshKeyFields.MlDsa(key);

                return true;
            }

            case SshKeyType.RSA:
            {
                if (
                    !SshRsaKey.TryRead(
                        data: ref data,
                        exponent: out ReadOnlySpan<byte> exponent,
                        modulus: out ReadOnlySpan<byte> modulus
                    )
                )
                {
                    return false;
                }

                fields = SshKeyFields.Rsa(exponent: exponent, modulus: modulus);

                return true;
            }

            case SshKeyType.UNKNOWN:
                return false;

            default:
                return TryReadEcdsa(type: type, data: ref data, fields: out fields);
        }
    }

    private static bool TryReadEd25519(
        SshKeyType type,
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out SshKeyFields? fields
    )
    {
        fields = null;

        if (!SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> key))
        {
            return false;
        }

        if (type != SshKeyType.ED25519_SK)
        {
            fields = SshKeyFields.Ed25519(type: type, key: key, application: default);

            return true;
        }

        if (!SshWireReader.TryReadCString(data: ref data, value: out ReadOnlySpan<byte> application))
        {
            return false;
        }

        fields = SshKeyFields.Ed25519(type: type, key: key, application: application);

        return true;
    }

    private static bool TryReadEcdsa(
        SshKeyType type,
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out SshKeyFields? fields
    )
    {
        fields = null;
        SshEcdsaCurve? curve = SshKeyNames.Curve(type);

        if (curve is null || !SshEcdsaKey.TryRead(data: ref data, curve: curve, point: out ReadOnlySpan<byte> point))
        {
            return false;
        }

        if (type != SshKeyType.ECDSA_SK_P256)
        {
            fields = SshKeyFields.Ecdsa(type: type, point: point, application: default);

            return true;
        }

        if (!SshWireReader.TryReadCString(data: ref data, value: out ReadOnlySpan<byte> application))
        {
            return false;
        }

        fields = SshKeyFields.Ecdsa(type: type, point: point, application: application);

        return true;
    }

    // After the certified key: the serial, the type, the key id, the principals, valid after, then valid before
    private static bool TryReadValidBefore(ReadOnlySpan<byte> data, out ulong validBefore)
    {
        validBefore = 0;

        return SshWireReader.TryReadUInt64(data: ref data, value: out _)
            && SshWireReader.TryReadUInt32(data: ref data, value: out _)
            && SshWireReader.TryReadString(data: ref data, value: out _)
            && SshWireReader.TryReadString(data: ref data, value: out _)
            && SshWireReader.TryReadUInt64(data: ref data, value: out _)
            && SshWireReader.TryReadUInt64(data: ref data, value: out validBefore);
    }
}
