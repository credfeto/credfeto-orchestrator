using System;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Credfeto.Orchestrator.Agents;

// The NIST prime curves OpenSSH's ECDSA keys use, y^2 = x^3 - 3x + b over the integers mod p, with the generator G of
// prime order n; each has cofactor 1, so any point on the curve but infinity is in the group. An ECDSA signature names
// the key type (ecdsa-sha2- and the curve's name) and hashes with the digest RFC 5656 gives the curve's size.
internal sealed class SshEcdsaCurve
{
    public static readonly SshEcdsaCurve P256 = new(
        name: "nistp256",
        fieldBytes: 32,
        p: "ffffffff00000001000000000000000000000000ffffffffffffffffffffffff",
        b: "5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b",
        n: "ffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551",
        g: "6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296"
            + "4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5"
    );

    public static readonly SshEcdsaCurve P384 = new(
        name: "nistp384",
        fieldBytes: 48,
        p: "fffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffeffffffff0000000000000000ffffffff",
        b: "b3312fa7e23ee7e4988e056be3f82d19181d9c6efe8141120314088f5013875ac656398d8a2ed19d2a85c8edd3ec2aef",
        n: "ffffffffffffffffffffffffffffffffffffffffffffffffc7634d81f4372ddf581a0db248b0a77aecec196accc52973",
        g: "aa87ca22be8b05378eb1c71ef320ad746e1d3b628ba79b9859f741e082542a385502f25dbf55296c3a545e3872760ab7"
            + "3617de4a96262c6f5d9e98bf9292dc29f8f41dbd289a147ce9da3113b5f0b8c00a60b1ce1d7e819d7a431d7c90ea0e5f"
    );

    public static readonly SshEcdsaCurve P521 = new(
        name: "nistp521",
        fieldBytes: 66,
        p: "01ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
            + "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff",
        b: "0051953eb9618e1c9a1f929a21a0b68540eea2da725b99b315f3b8b489918ef109"
            + "e156193951ec7e937b1652c0bd3bb1bf073573df883d2c34f1ef451fd46b503f00",
        n: "01ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
            + "fa51868783bf2f966b7fcc0148f709a5d03bb5c9b8899c47aebb6fb71e91386409",
        g: "00c6858e06b70404e9cd9e3ecb662395b4429c648139053fb521f828af606b4d"
            + "3dbaa14b5e77efe75928fe1dc127a2ffa8de3348b3c1856a429bf97e7e31c2e5bd66"
            + "011839296a789a3bc0045c8a5fb42c7d1bd998f54449579b446817afbd17273e66"
            + "2c97ee72995ef42640c550b9013fad0761353c7086a272c24088be94769fd16650"
    );

    private readonly BigInteger _b;
    private readonly int _fieldBytes;
    private readonly byte[] _name;
    private readonly BigInteger _p;
    private readonly byte[] _signatureType;

    private SshEcdsaCurve(string name, int fieldBytes, string p, string b, string n, string g)
    {
        this._name = Encoding.ASCII.GetBytes(name);
        this._signatureType = Encoding.ASCII.GetBytes("ecdsa-sha2-" + name);
        this._fieldBytes = fieldBytes;
        this._p = Parse(p);
        this._b = Parse(b);
        this.Order = Parse(n);
        this.Generator = SshEcdsaPoint.FromAffine(
            x: Parse(g[..(2 * fieldBytes)]),
            y: Parse(g[(2 * fieldBytes)..]),
            p: this._p
        );
    }

    public BigInteger Order { get; }

    // The curve's name as a key holds it (nistp256, nistp384 or nistp521)
    public ReadOnlySpan<byte> Name => this._name;

    public SshEcdsaPoint Generator { get; }

    public bool IsNamed(ReadOnlySpan<byte> name)
    {
        return name.SequenceEqual(this._name);
    }

    public bool IsSignatureType(ReadOnlySpan<byte> type)
    {
        return type.SequenceEqual(this._signatureType);
    }

    // What EC_POINT_oct2point accepts in the uncompressed form: 04, then x and y in exactly the field's length, each
    // less than p, the point on the curve
    public bool IsUncompressedPoint(ReadOnlySpan<byte> point)
    {
        if (point.Length != 1 + 2 * this._fieldBytes || point[0] != 0x04)
        {
            return false;
        }

        BigInteger x = this.X(point);
        BigInteger y = this.Y(point);

        return x < this._p && y < this._p && (y * y - x * x * x + 3 * x - this._b) % this._p == BigInteger.Zero;
    }

    // A point IsUncompressedPoint accepts
    public SshEcdsaPoint Point(ReadOnlySpan<byte> point)
    {
        return SshEcdsaPoint.FromAffine(x: this.X(point), y: this.Y(point), p: this._p);
    }

    public byte[] Hash(ReadOnlySpan<byte> data)
    {
        return this._fieldBytes switch
        {
            32 => SHA256.HashData(data),
            48 => SHA384.HashData(data),
            _ => SHA512.HashData(data),
        };
    }

    private BigInteger X(ReadOnlySpan<byte> point)
    {
        return Unsigned(point.Slice(start: 1, length: this._fieldBytes));
    }

    private BigInteger Y(ReadOnlySpan<byte> point)
    {
        return Unsigned(point[(1 + this._fieldBytes)..]);
    }

    private static BigInteger Unsigned(ReadOnlySpan<byte> bytes)
    {
        return new(value: bytes, isUnsigned: true, isBigEndian: true);
    }

    private static BigInteger Parse(string hex)
    {
        return BigInteger.Parse(
            "0" + hex,
            style: NumberStyles.AllowHexSpecifier,
            provider: CultureInfo.InvariantCulture
        );
    }
}
