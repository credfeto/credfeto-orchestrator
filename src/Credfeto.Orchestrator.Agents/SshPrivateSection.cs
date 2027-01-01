using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Credfeto.Orchestrator.Agents;

// Reads one private key as OpenSSH 10.6p2's sshkey_private_deserialize does. The type name is a C string naming a plain
// type or a certificate type (anything else fails). A plain key's public fields come first (as the public blob holds
// them, but RSA's modulus before its exponent and a security key's application with its private fields), then its
// private fields: ed25519 a 32-byte key and a 64-byte secret key; ML-DSA-44 with ed25519 its 1344-byte key and a
// 64-byte seed; ECDSA the curve's name and point (SshEcdsaKey) and the private exponent, which must have more bits than
// half the order's and be less than the order less one (sshkey_ec_validate_private); a security key its application (a
// C string), flags (a byte), key handle and reserved bytes (strings); RSA the modulus, exponent, d, iqmp, p and q, each
// an mpint sshbuf_get_bignum2 takes, then p and q other than one (the CRT parameters are d mod p-1 and q-1) and a
// modulus of at least 1024 bits (OpenSSL takes any other values, an even modulus and a zero q included). A certificate's private key starts with the
// certificate blob (SshPublicKey, of the same type but for an ECDSA curve, which OpenSSH leaves unchecked), then only
// the private fields (ed25519 and security key ed25519 repeat the ed25519 key, which with a security key's application
// must match the certificate's).
internal static class SshPrivateSection
{
    private const int ED25519_KEY_BYTES = 32;
    private const int ED25519_SECRET_BYTES = 64;
    private const int MLDSA44_ED25519_KEY_BYTES = 1312 + ED25519_KEY_BYTES;
    private const int MLDSA44_ED25519_SEED_BYTES = 32 + ED25519_KEY_BYTES;
    private const int MIN_MODULUS_BITS = 1024;

    public static bool TryRead(ref ReadOnlySpan<byte> data, [NotNullWhen(true)] out SshPrivateKey? key)
    {
        key = null;

        if (!SshWireReader.TryReadCString(data: ref data, value: out ReadOnlySpan<byte> name))
        {
            return false;
        }

        SshKeyType type = SshKeyTypes.Find(name);

        if (type != SshKeyType.UNKNOWN)
        {
            return TryReadPlain(type: type, data: ref data, key: out key);
        }

        type = SshKeyTypes.FindCertified(name);

        if (
            type == SshKeyType.UNKNOWN
            || !SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> blob)
            || !SshPublicKey.TryRead(blob: blob, key: out SshPublicKey? certificate)
            || !certificate.IsCertificate
            || SshKeyNames.Family(certificate.Fields.Type) != SshKeyNames.Family(type)
            || !TryReadCertifiedSecret(certificate: certificate.Fields, data: ref data, secret: out byte[]? secret)
        )
        {
            return false;
        }

        key = new(fields: certificate.Fields, secret: secret, certificate: blob.ToArray());

        return true;
    }

    private static bool TryReadPlain(
        SshKeyType type,
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out SshPrivateKey? key
    )
    {
        key = null;
        SshKeyFields? fields;
        byte[]? secret;

        switch (type)
        {
            case SshKeyType.ED25519:
            case SshKeyType.ED25519_SK:
                return TryReadEd25519(type: type, data: ref data, key: out key);

            case SshKeyType.MLDSA44_ED25519:
            {
                if (
                    !TryReadFixed(
                        data: ref data,
                        length: MLDSA44_ED25519_KEY_BYTES,
                        value: out ReadOnlySpan<byte> mldsa
                    ) || !TryReadFixedString(data: ref data, length: MLDSA44_ED25519_SEED_BYTES, value: out secret)
                )
                {
                    return false;
                }

                fields = SshKeyFields.MlDsa(mldsa);

                break;
            }

            case SshKeyType.RSA:
                return TryReadRsa(data: ref data, key: out key);

            default:
                return TryReadEcdsa(type: type, data: ref data, key: out key);
        }

        key = new(fields: fields, secret: secret, certificate: null);

        return true;
    }

    private static bool TryReadEd25519(
        SshKeyType type,
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out SshPrivateKey? key
    )
    {
        key = null;
        byte[]? secret;
        SshKeyFields fields;

        if (!TryReadFixed(data: ref data, length: ED25519_KEY_BYTES, value: out ReadOnlySpan<byte> ed25519))
        {
            return false;
        }

        if (type == SshKeyType.ED25519)
        {
            if (!TryReadFixedString(data: ref data, length: ED25519_SECRET_BYTES, value: out secret))
            {
                return false;
            }

            fields = SshKeyFields.Ed25519(type: type, key: ed25519, application: default);
        }
        else
        {
            if (!TryReadSecurityKey(data: ref data, application: out byte[]? application, secret: out secret))
            {
                return false;
            }

            fields = SshKeyFields.Ed25519(type: type, key: ed25519, application: application);
        }

        key = new(fields: fields, secret: secret, certificate: null);

        return true;
    }

    private static bool TryReadEcdsa(
        SshKeyType type,
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out SshPrivateKey? key
    )
    {
        key = null;
        SshEcdsaCurve curve = SshKeyNames.Curve(type) ?? throw new ArgumentOutOfRangeException(nameof(type));

        if (!SshEcdsaKey.TryRead(data: ref data, curve: curve, point: out ReadOnlySpan<byte> point))
        {
            return false;
        }

        if (type == SshKeyType.ECDSA_SK_P256)
        {
            if (!TryReadSecurityKey(data: ref data, application: out byte[]? application, secret: out byte[]? sk))
            {
                return false;
            }

            key = new(
                fields: SshKeyFields.Ecdsa(type: type, point: point, application: application),
                secret: sk,
                certificate: null
            );

            return true;
        }

        if (!TryReadEcdsaSecret(curve: curve, data: ref data, secret: out byte[]? secret))
        {
            return false;
        }

        key = new(
            fields: SshKeyFields.Ecdsa(type: type, point: point, application: default),
            secret: secret,
            certificate: null
        );

        return true;
    }

    private static bool TryReadRsa(ref ReadOnlySpan<byte> data, [NotNullWhen(true)] out SshPrivateKey? key)
    {
        key = null;

        if (
            !SshBignum.TryRead(data: ref data, magnitude: out ReadOnlySpan<byte> modulus)
            || !SshBignum.TryRead(data: ref data, magnitude: out ReadOnlySpan<byte> exponent)
            || !TryReadRsaSecret(modulus: modulus, data: ref data, secret: out byte[]? secret)
        )
        {
            return false;
        }

        key = new(fields: SshKeyFields.Rsa(exponent: exponent, modulus: modulus), secret: secret, certificate: null);

        return true;
    }

    // The private fields of a certificate's key, which come after the certificate blob
    private static bool TryReadCertifiedSecret(
        SshKeyFields certificate,
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out byte[]? secret
    )
    {
        secret = null;

        switch (certificate.Type)
        {
            case SshKeyType.ED25519:
                return TryReadFixed(data: ref data, length: ED25519_KEY_BYTES, value: out ReadOnlySpan<byte> ed25519)
                    && ed25519.SequenceEqual(certificate.Ed25519Key)
                    && TryReadFixedString(data: ref data, length: ED25519_SECRET_BYTES, value: out secret);
            case SshKeyType.ED25519_SK:
                return TryReadFixed(data: ref data, length: ED25519_KEY_BYTES, value: out ReadOnlySpan<byte> skKey)
                    && TryReadSecurityKey(data: ref data, application: out byte[]? skApplication, secret: out secret)
                    && skApplication.AsSpan().SequenceEqual(certificate.Application)
                    && skKey.SequenceEqual(certificate.Ed25519Key);
            case SshKeyType.MLDSA44_ED25519:
                return TryReadFixedString(data: ref data, length: MLDSA44_ED25519_SEED_BYTES, value: out secret);
            case SshKeyType.ECDSA_SK_P256:
                return TryReadSecurityKey(data: ref data, application: out byte[]? application, secret: out secret)
                    && application.AsSpan().SequenceEqual(certificate.Application);
            case SshKeyType.RSA:
                return TryReadRsaSecret(modulus: certificate.Modulus, data: ref data, secret: out secret);
            default:
                return TryReadEcdsaSecret(
                    curve: SshKeyNames.Curve(certificate.Type)
                        ?? throw new ArgumentOutOfRangeException(nameof(certificate)),
                    data: ref data,
                    secret: out secret
                );
        }
    }

    // The private exponent, checked as sshkey_ec_validate_private checks it
    private static bool TryReadEcdsaSecret(
        SshEcdsaCurve curve,
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out byte[]? secret
    )
    {
        secret = null;

        if (
            !SshBignum.TryRead(data: ref data, magnitude: out ReadOnlySpan<byte> exponent)
            || !IsEcdsaSecret(curve: curve, exponent: exponent)
        )
        {
            return false;
        }

        secret = new SshWireWriter().PutBignum(exponent).ToArray();

        return true;
    }

    public static bool IsEcdsaSecret(SshEcdsaCurve curve, ReadOnlySpan<byte> exponent)
    {
        BigInteger order = curve.Order;
        BigInteger value = new(value: exponent, isUnsigned: true, isBigEndian: true);

        return SshBignum.BitLength(exponent) > (int)(order.GetBitLength() / 2) && value < order - 1;
    }

    // d, iqmp, p and q after the modulus and exponent (or the certificate's)
    private static bool TryReadRsaSecret(
        scoped ReadOnlySpan<byte> modulus,
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out byte[]? secret
    )
    {
        secret = null;

        if (
            !SshBignum.TryRead(data: ref data, magnitude: out ReadOnlySpan<byte> d)
            || !SshBignum.TryRead(data: ref data, magnitude: out ReadOnlySpan<byte> iqmp)
            || !SshBignum.TryRead(data: ref data, magnitude: out ReadOnlySpan<byte> p)
            || !SshBignum.TryRead(data: ref data, magnitude: out ReadOnlySpan<byte> q)
            || !IsRsaKey(modulus: modulus, p: p, q: q)
        )
        {
            return false;
        }

        secret = RsaSecret(d: d, iqmp: iqmp, p: p, q: q);

        return true;
    }

    public static bool IsRsaKey(
        scoped ReadOnlySpan<byte> modulus,
        scoped ReadOnlySpan<byte> p,
        scoped ReadOnlySpan<byte> q
    )
    {
        return !IsOne(p) && !IsOne(q) && IsLongModulus(modulus);
    }

    // sshkey_check_rsa_length
    public static bool IsLongModulus(scoped ReadOnlySpan<byte> modulus)
    {
        return SshBignum.BitLength(modulus) >= MIN_MODULUS_BITS;
    }

    public static byte[] RsaSecret(
        ReadOnlySpan<byte> d,
        ReadOnlySpan<byte> iqmp,
        ReadOnlySpan<byte> p,
        ReadOnlySpan<byte> q
    )
    {
        return new SshWireWriter().PutBignum(d).PutBignum(iqmp).PutBignum(p).PutBignum(q).ToArray();
    }

    // A magnitude SshBignum gave, so with no leading zero byte
    private static bool IsOne(ReadOnlySpan<byte> magnitude)
    {
        return magnitude.Length == 1 && magnitude[0] == 1;
    }

    // sshkey_private_deserialize_sk: the application, flags, key handle and reserved bytes, written back as read
    private static bool TryReadSecurityKey(
        ref ReadOnlySpan<byte> data,
        [NotNullWhen(true)] out byte[]? application,
        [NotNullWhen(true)] out byte[]? secret
    )
    {
        application = null;
        secret = null;

        if (
            !SshWireReader.TryReadCString(data: ref data, value: out ReadOnlySpan<byte> app)
            || !SshWireReader.TryReadByte(data: ref data, value: out byte flags)
            || !SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> handle)
            || !SshWireReader.TryReadString(data: ref data, value: out ReadOnlySpan<byte> reserved)
        )
        {
            return false;
        }

        application = app.ToArray();
        secret = new SshWireWriter().PutCString(app).PutByte(flags).PutString(handle).PutString(reserved).ToArray();

        return true;
    }

    private static bool TryReadFixed(ref ReadOnlySpan<byte> data, int length, out ReadOnlySpan<byte> value)
    {
        return SshWireReader.TryReadString(data: ref data, value: out value) && value.Length == length;
    }

    // A string of exactly the length, as the wire string the private fields hold
    private static bool TryReadFixedString(
        ref ReadOnlySpan<byte> data,
        int length,
        [NotNullWhen(true)] out byte[]? value
    )
    {
        value = null;

        if (!TryReadFixed(data: ref data, length: length, value: out ReadOnlySpan<byte> bytes))
        {
            return false;
        }

        value = new SshWireWriter().PutString(bytes).ToArray();

        return true;
    }
}
