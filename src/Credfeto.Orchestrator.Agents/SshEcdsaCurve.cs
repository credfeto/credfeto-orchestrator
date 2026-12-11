using System;
using System.Globalization;
using System.Numerics;

namespace Credfeto.Orchestrator.Agents;

// The NIST prime curves OpenSSH's ECDSA keys use, y^2 = x^3 - 3x + b over the integers mod p; each has cofactor 1, so
// any point on the curve but infinity is in the group
internal sealed class SshEcdsaCurve
{
    public static readonly SshEcdsaCurve P256 = new(
        name: "nistp256"u8.ToArray(),
        fieldBytes: 32,
        p: "ffffffff00000001000000000000000000000000ffffffffffffffffffffffff",
        b: "5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b"
    );

    public static readonly SshEcdsaCurve P384 = new(
        name: "nistp384"u8.ToArray(),
        fieldBytes: 48,
        p: "fffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffeffffffff0000000000000000ffffffff",
        b: "b3312fa7e23ee7e4988e056be3f82d19181d9c6efe8141120314088f5013875ac656398d8a2ed19d2a85c8edd3ec2aef"
    );

    public static readonly SshEcdsaCurve P521 = new(
        name: "nistp521"u8.ToArray(),
        fieldBytes: 66,
        p: "01ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"
            + "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff",
        b: "0051953eb9618e1c9a1f929a21a0b68540eea2da725b99b315f3b8b489918ef109"
            + "e156193951ec7e937b1652c0bd3bb1bf073573df883d2c34f1ef451fd46b503f00"
    );

    private readonly BigInteger _b;
    private readonly int _fieldBytes;
    private readonly byte[] _name;
    private readonly BigInteger _p;

    private SshEcdsaCurve(byte[] name, int fieldBytes, string p, string b)
    {
        this._name = name;
        this._fieldBytes = fieldBytes;
        this._p = Parse(p);
        this._b = Parse(b);
    }

    public bool IsNamed(ReadOnlySpan<byte> name)
    {
        return name.SequenceEqual(this._name);
    }

    // What EC_POINT_oct2point accepts in the uncompressed form: 04, then x and y in exactly the field's length, each
    // less than p, the point on the curve
    public bool IsUncompressedPoint(ReadOnlySpan<byte> point)
    {
        if (point.Length != 1 + 2 * this._fieldBytes || point[0] != 0x04)
        {
            return false;
        }

        BigInteger x = Unsigned(point.Slice(start: 1, length: this._fieldBytes));
        BigInteger y = Unsigned(point[(1 + this._fieldBytes)..]);

        return x < this._p && y < this._p && (y * y - x * x * x + 3 * x - this._b) % this._p == BigInteger.Zero;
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
