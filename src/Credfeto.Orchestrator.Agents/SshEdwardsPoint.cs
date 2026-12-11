using System;
using System.Globalization;
using System.Numerics;

namespace Credfeto.Orchestrator.Agents;

// A point on edwards25519, -x^2 + y^2 = 1 + d x^2 y^2 over the integers mod p = 2^255 - 19, in extended coordinates
// (x = X/Z, y = Y/Z, xy = T/Z). The addition law (add-2008-hwcd-3) is complete, so it doubles a point and adds the
// small-order points too, as OpenSSL's ge_* arithmetic does. Nothing here is constant time: it only checks public
// signatures.
internal sealed class SshEdwardsPoint
{
    public static readonly BigInteger P = (BigInteger.One << 255) - 19;

    public static readonly BigInteger D = Mod(-121665 * Inverse(121666));

    public static readonly SshEdwardsPoint Identity = new(x: BigInteger.Zero, y: BigInteger.One, z: BigInteger.One);

    private static readonly BigInteger TwoD = Mod(2 * D);

    private readonly BigInteger _t;
    private readonly BigInteger _x;
    private readonly BigInteger _y;
    private readonly BigInteger _z;

    private SshEdwardsPoint(BigInteger x, BigInteger y, BigInteger z)
        : this(x: x, y: y, z: z, t: Mod(x * y * Inverse(z))) { }

    private SshEdwardsPoint(BigInteger x, BigInteger y, BigInteger z, BigInteger t)
    {
        this._x = x;
        this._y = y;
        this._z = z;
        this._t = t;
    }

    public static SshEdwardsPoint FromAffine(BigInteger x, BigInteger y)
    {
        return new(x: Mod(x), y: Mod(y), z: BigInteger.One);
    }

    public SshEdwardsPoint Negate()
    {
        return new(x: Mod(-this._x), y: this._y, z: this._z, t: Mod(-this._t));
    }

    public SshEdwardsPoint Add(SshEdwardsPoint other)
    {
        BigInteger a = Mod((this._y - this._x) * (other._y - other._x));
        BigInteger b = Mod((this._y + this._x) * (other._y + other._x));
        BigInteger c = Mod(this._t * TwoD * other._t);
        BigInteger d = Mod(2 * this._z * other._z);
        BigInteger e = b - a;
        BigInteger f = d - c;
        BigInteger g = d + c;
        BigInteger h = b + a;

        return new(x: Mod(e * f), y: Mod(g * h), z: Mod(f * g), t: Mod(e * h));
    }

    // Double and add from the lowest bit; the scalar is not negative
    public SshEdwardsPoint Multiply(BigInteger scalar)
    {
        SshEdwardsPoint result = Identity;
        SshEdwardsPoint addend = this;

        while (!scalar.IsZero)
        {
            if (!scalar.IsEven)
            {
                result = result.Add(addend);
            }

            addend = addend.Add(addend);
            scalar >>= 1;
        }

        return result;
    }

    // The canonical encoding ge_tobytes writes: y mod p in 32 little-endian bytes, the top bit x's lowest bit
    public byte[] Encode()
    {
        BigInteger inverse = Inverse(this._z);
        BigInteger x = Mod(this._x * inverse);
        BigInteger y = Mod(this._y * inverse);
        byte[] encoded = new byte[32];

        if (!y.TryWriteBytes(destination: encoded, bytesWritten: out _, isUnsigned: true, isBigEndian: false))
        {
            throw new InvalidOperationException("y does not fit in 32 bytes");
        }

        encoded[^1] |= (byte)(x.IsEven ? 0 : 0x80);

        return encoded;
    }

    public static BigInteger Mod(BigInteger value)
    {
        BigInteger remainder = value % P;

        return remainder.Sign < 0 ? remainder + P : remainder;
    }

    public static BigInteger Inverse(BigInteger value)
    {
        return BigInteger.ModPow(value: Mod(value), exponent: P - 2, modulus: P);
    }

    public static BigInteger Parse(string digits)
    {
        return BigInteger.Parse(digits, provider: CultureInfo.InvariantCulture);
    }
}
