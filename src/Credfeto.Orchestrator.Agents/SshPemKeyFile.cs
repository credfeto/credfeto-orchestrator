using System;
using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Text;

namespace Credfeto.Orchestrator.Agents;

// Reads a PEM private key as OpenSSH 10.6p2's sshkey_parse_private_pem_fileblob does with the empty passphrase, for the
// unencrypted forms: the first PEM block labelled as a private key decides ("RSA PRIVATE KEY" PKCS#1, "EC PRIVATE KEY"
// SEC1, "PRIVATE KEY" PKCS#8 holding RSA, EC or Ed25519; "ENCRYPTED PRIVATE KEY", or a block with headers such as the
// legacy encryption's, fails as the empty passphrase does). RSA needs a modulus of at least 1024 bits (nothing more: OpenSSL
// does not complete its CRT parameters here); EC a named curve OpenSSH has (P-256, P-384 or P-521), a point on it and a private exponent
// sshkey_ec_validate_private takes; Ed25519 a 32-byte seed, whose public key is derived as OpenSSL derives it. A PEM key
// has no comment. The RSA and EC keys are read by .NET's importers.
internal static class SshPemKeyFile
{
    private const string P256_OID = "1.2.840.10045.3.1.7";
    private const string P384_OID = "1.3.132.0.34";
    private const string P521_OID = "1.3.132.0.35";
    private const int ED25519_SEED_BYTES = 32;

    // The algorithm identifiers' object identifiers as DER encodes them: rsaEncryption, id-ecPublicKey and id-Ed25519
    private static ReadOnlySpan<byte> RsaAlgorithm =>
        [0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x01];

    private static ReadOnlySpan<byte> EcAlgorithm => [0x06, 0x07, 0x2a, 0x86, 0x48, 0xce, 0x3d, 0x02, 0x01];

    private static ReadOnlySpan<byte> Ed25519Algorithm => [0x06, 0x03, 0x2b, 0x65, 0x70];

    public static bool TryRead(ReadOnlySpan<byte> blob, [NotNullWhen(true)] out SshPrivateKey? key)
    {
        key = null;

        if (!TryFindBlock(blob: blob, label: out string? label, der: out byte[]? der))
        {
            return false;
        }

        try
        {
            return label switch
            {
                "RSA PRIVATE KEY" => TryReadRsa(der: der, pkcs8: false, key: out key),
                "EC PRIVATE KEY" => TryReadEc(der: der, pkcs8: false, key: out key),
                "PRIVATE KEY" => TryReadPkcs8(der: der, key: out key),
                _ => false,
            };
        }
        catch (CryptographicException)
        {
            key = null;

            return false;
        }
        catch (AsnContentException)
        {
            key = null;

            return false;
        }
    }

    private static bool TryFindBlock(
        ReadOnlySpan<byte> blob,
        [NotNullWhen(true)] out string? label,
        [NotNullWhen(true)] out byte[]? der
    )
    {
        label = null;
        der = null;
        ReadOnlySpan<char> text = Encoding.Latin1.GetString(blob);

        while (PemEncoding.TryFind(pemData: text, fields: out PemFields fields))
        {
            string found = new(text[fields.Label]);

            if (IsPrivateKeyLabel(found))
            {
                byte[] decoded = new byte[fields.DecodedDataLength];

                if (
                    !Convert.TryFromBase64Chars(
                        chars: text[fields.Base64Data],
                        bytes: decoded,
                        bytesWritten: out int written
                    )
                )
                {
                    return false;
                }

                label = found;
                der = decoded[..written];

                return true;
            }

            text = text[fields.Location.End..];
        }

        return false;
    }

    private static bool IsPrivateKeyLabel(string label)
    {
        return StringComparer.Ordinal.Equals(x: label, y: "RSA PRIVATE KEY")
            || StringComparer.Ordinal.Equals(x: label, y: "EC PRIVATE KEY")
            || StringComparer.Ordinal.Equals(x: label, y: "PRIVATE KEY")
            || StringComparer.Ordinal.Equals(x: label, y: "ENCRYPTED PRIVATE KEY");
    }

    private static bool TryReadPkcs8(byte[] der, [NotNullWhen(true)] out SshPrivateKey? key)
    {
        key = null;
        AsnReader info = new AsnReader(data: der, ruleSet: AsnEncodingRules.BER).ReadSequence();
        _ = info.ReadInteger();
        AsnReader algorithm = info.ReadSequence();
        ReadOnlySpan<byte> oid = algorithm.ReadEncodedValue().Span;

        return oid.SequenceEqual(RsaAlgorithm)
            ? TryReadRsa(der: der, pkcs8: true, key: out key)
            : TryReadPkcs8Curve(der: der, oid: oid, algorithm: algorithm, info: info, key: out key);
    }

    // An EC PrivateKeyInfo goes to the EC importer; an Ed25519 one has no algorithm parameters, and its privateKey is an
    // OCTET STRING
    private static bool TryReadPkcs8Curve(
        byte[] der,
        scoped ReadOnlySpan<byte> oid,
        AsnReader algorithm,
        AsnReader info,
        [NotNullWhen(true)] out SshPrivateKey? key
    )
    {
        key = null;

        return oid.SequenceEqual(EcAlgorithm)
            ? TryReadEc(der: der, pkcs8: true, key: out key)
            : oid.SequenceEqual(Ed25519Algorithm)
                && !algorithm.HasData
                && TryReadEd25519(privateKey: info.ReadOctetString(), key: out key);
    }

    private static bool TryReadRsa(byte[] der, bool pkcs8, [NotNullWhen(true)] out SshPrivateKey? key)
    {
        key = null;
        using RSA rsa = RSA.Create();

        if (pkcs8)
        {
            rsa.ImportPkcs8PrivateKey(source: der, bytesRead: out _);
        }
        else
        {
            rsa.ImportRSAPrivateKey(source: der, bytesRead: out _);
        }

        RSAParameters parameters = rsa.ExportParameters(true);

        if (
            parameters.Modulus is null
            || parameters.Exponent is null
            || parameters.D is null
            || parameters.P is null
            || parameters.Q is null
            || parameters.InverseQ is null
        )
        {
            return false;
        }

        SshKeyFields fields = SshKeyFields.Rsa(exponent: parameters.Exponent, modulus: parameters.Modulus);

        if (!SshPrivateSection.IsLongModulus(fields.Modulus))
        {
            return false;
        }

        key = new(
            fields: fields,
            secret: SshPrivateSection.RsaSecret(
                d: parameters.D,
                iqmp: parameters.InverseQ,
                p: parameters.P,
                q: parameters.Q
            ),
            certificate: null
        );

        return true;
    }

    private static bool TryReadEc(byte[] der, bool pkcs8, [NotNullWhen(true)] out SshPrivateKey? key)
    {
        key = null;
        using ECDsa ecdsa = ECDsa.Create();

        if (pkcs8)
        {
            ecdsa.ImportPkcs8PrivateKey(source: der, bytesRead: out _);
        }
        else
        {
            ecdsa.ImportECPrivateKey(source: der, bytesRead: out _);
        }

        ECParameters parameters = ecdsa.ExportParameters(true);
        (SshKeyType type, SshEcdsaCurve? curve) = parameters.Curve.IsNamed
            ? parameters.Curve.Oid.Value switch
            {
                P256_OID => (SshKeyType.ECDSA_P256, SshEcdsaCurve.P256),
                P384_OID => (SshKeyType.ECDSA_P384, SshEcdsaCurve.P384),
                P521_OID => (SshKeyType.ECDSA_P521, SshEcdsaCurve.P521),
                _ => (SshKeyType.UNKNOWN, null),
            }
            : (SshKeyType.UNKNOWN, null);

        if (curve is null || parameters.Q.X is null || parameters.Q.Y is null || parameters.D is null)
        {
            return false;
        }

        byte[] point = [0x04, .. parameters.Q.X, .. parameters.Q.Y];
        byte[] exponent = Trim(parameters.D);

        if (!curve.IsUncompressedPoint(point) || !SshPrivateSection.IsEcdsaSecret(curve: curve, exponent: exponent))
        {
            return false;
        }

        key = new(
            fields: SshKeyFields.Ecdsa(type: type, point: point, application: default),
            secret: new SshWireWriter().PutBignum(exponent).ToArray(),
            certificate: null
        );

        return true;
    }

    // RFC 8410's CurvePrivateKey: an OCTET STRING of the 32-byte seed inside the PKCS#8 privateKey
    private static bool TryReadEd25519(byte[] privateKey, [NotNullWhen(true)] out SshPrivateKey? key)
    {
        key = null;
        AsnReader reader = new(data: privateKey, ruleSet: AsnEncodingRules.BER);
        byte[] seed = reader.ReadOctetString();

        if (reader.HasData || seed.Length != ED25519_SEED_BYTES)
        {
            return false;
        }

        byte[] publicKey = SshEd25519.PublicKey(seed);

        key = new(
            fields: SshKeyFields.Ed25519(type: SshKeyType.ED25519, key: publicKey, application: default),
            secret: new SshWireWriter().PutString([.. seed, .. publicKey]).ToArray(),
            certificate: null
        );

        return true;
    }

    private static byte[] Trim(byte[] magnitude)
    {
        int first = magnitude.AsSpan().IndexOfAnyExcept((byte)0);

        return first < 0 ? [] : magnitude[first..];
    }
}
