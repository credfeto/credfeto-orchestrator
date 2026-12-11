using System;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;

namespace Credfeto.Orchestrator.Agents.Tests;

// An ECDSA CA on the NIST curve of the given bits, its key made by .NET, signing as ssh-keygen does: the type name,
// then r and s as mpints in a string
internal sealed class SshTestEcdsaCa : IDisposable
{
    private readonly int _bits;
    private readonly ECDsa _key;

    public SshTestEcdsaCa(int bits)
    {
        this._bits = bits;
        this._key = ECDsa.Create(
            bits switch
            {
                256 => ECCurve.NamedCurves.nistP256,
                384 => ECCurve.NamedCurves.nistP384,
                _ => ECCurve.NamedCurves.nistP521,
            }
        );
    }

    public string Type => "ecdsa-sha2-" + this.Curve;

    public BigInteger Order =>
        BigInteger.Parse(
            this._bits switch
            {
                256 => "0ffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551",
                384 => "0ffffffffffffffffffffffffffffffffffffffffffffffffc7634d81f4372ddf5"
                    + "81a0db248b0a77aecec196accc52973",
                _ => "01ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
                    + "fa51868783bf2f966b7fcc0148f709a5d03bb5c9b8899c47aebb6fb71e91386409",
            },
            style: NumberStyles.AllowHexSpecifier,
            provider: CultureInfo.InvariantCulture
        );

    private string Curve => "nistp" + this._bits.ToString(CultureInfo.InvariantCulture);

    public void Dispose()
    {
        this._key.Dispose();
    }

    // The CA key's blob: its type, its curve and its point
    public byte[] PublicKey()
    {
        ECPoint q = this._key.ExportParameters(false).Q;

        return [.. SshWire.Str(this.Type), .. SshWire.Str(this.Curve), .. SshWire.Str([4, .. q.X!, .. q.Y!])];
    }

    public byte[] Sign(byte[] data)
    {
        (BigInteger r, BigInteger s) = this.Numbers(data);

        return this.Signature(r: r, s: s);
    }

    // r and s of a signature over the data
    public (BigInteger R, BigInteger S) Numbers(byte[] data)
    {
        byte[] signature = this._key.SignData(
            data: data,
            hashAlgorithm: this._bits switch
            {
                256 => HashAlgorithmName.SHA256,
                384 => HashAlgorithmName.SHA384,
                _ => HashAlgorithmName.SHA512,
            },
            signatureFormat: DSASignatureFormat.IeeeP1363FixedFieldConcatenation
        );
        int half = signature.Length / 2;

        return (Unsigned(signature[..half]), Unsigned(signature[half..]));
    }

    // r and s of a signature over the data as two mpints, as the inside of a signature's string holds them
    public byte[] Mpints(byte[] data)
    {
        (BigInteger r, BigInteger s) = this.Numbers(data);

        return [.. SshWire.Mpint(SshWire.Magnitude(r)), .. SshWire.Mpint(SshWire.Magnitude(s))];
    }

    // The signature wire form for any r and s, with any bytes after them
    public byte[] Signature(BigInteger r, BigInteger s, string? type = null, byte[]? after = null)
    {
        byte[] numbers =
        [
            .. SshWire.Mpint(SshWire.Magnitude(r)),
            .. SshWire.Mpint(SshWire.Magnitude(s)),
            .. after ?? [],
        ];

        return [.. SshWire.Str(type ?? this.Type), .. SshWire.Str(numbers)];
    }

    private static BigInteger Unsigned(byte[] bytes)
    {
        return new(value: bytes, isUnsigned: true, isBigEndian: true);
    }
}
