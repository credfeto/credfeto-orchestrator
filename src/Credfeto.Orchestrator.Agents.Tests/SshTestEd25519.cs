using System;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;

namespace Credfeto.Orchestrator.Agents.Tests;

// An ed25519 signer for the tests, as RFC 8032 section 5.1.6 signs (the key from a 32-byte seed), in extended
// coordinates over BigInteger: slow, and for tests only
internal sealed class SshTestEd25519
{
    private static readonly BigInteger P = (BigInteger.One << 255) - 19;

    private static readonly BigInteger L =
        (BigInteger.One << 252)
        + BigInteger.Parse("27742317777372353535851937790883648493", provider: CultureInfo.InvariantCulture);

    private static readonly BigInteger D = Mod(-121665 * Inverse(121666));

    private static readonly (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) Base = MakeBase();

    private readonly BigInteger _scalar;
    private readonly byte[] _prefix;

    public SshTestEd25519(byte seed)
    {
        byte[] hash = SHA512.HashData([.. new byte[31], seed]);
        hash[0] &= 248;
        hash[31] &= 127;
        hash[31] |= 64;
        this._scalar = LittleEndian(hash.AsSpan(start: 0, length: 32));
        this._prefix = hash[32..];
        this.PublicKey = Encode(Multiply(point: Base, scalar: this._scalar));
    }

    public byte[] PublicKey { get; }

    // R || S
    public byte[] Sign(byte[] message)
    {
        BigInteger r = LittleEndian(SHA512.HashData([.. this._prefix, .. message])) % L;
        byte[] encodedR = Encode(Multiply(point: Base, scalar: r));
        BigInteger k = LittleEndian(SHA512.HashData([.. encodedR, .. this.PublicKey, .. message])) % L;
        BigInteger s = (r + k * this._scalar) % L;

        return [.. encodedR, .. ToLittleEndian(s)];
    }

    private static (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) MakeBase()
    {
        BigInteger y = Mod(4 * Inverse(5));
        BigInteger x2 = Mod((y * y - 1) * Inverse(D * y * y + 1));
        BigInteger x = BigInteger.ModPow(value: x2, exponent: (P + 3) / 8, modulus: P);

        if (Mod(x * x - x2) != 0)
        {
            x = Mod(x * BigInteger.ModPow(value: 2, exponent: (P - 1) / 4, modulus: P));
        }

        if (!x.IsEven)
        {
            x = P - x;
        }

        return (x, y, BigInteger.One, Mod(x * y));
    }

    private static (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) Multiply(
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) point,
        BigInteger scalar
    )
    {
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) result = (0, 1, 1, 0);

        while (!scalar.IsZero)
        {
            if (!scalar.IsEven)
            {
                result = Add(left: result, right: point);
            }

            point = Add(left: point, right: point);
            scalar >>= 1;
        }

        return result;
    }

    // RFC 8032 section 5.1.4
    private static (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) Add(
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) left,
        (BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) right
    )
    {
        BigInteger a = Mod((left.Y - left.X) * (right.Y - right.X));
        BigInteger b = Mod((left.Y + left.X) * (right.Y + right.X));
        BigInteger c = Mod(left.T * 2 * D * right.T);
        BigInteger d = Mod(left.Z * 2 * right.Z);
        BigInteger e = b - a;
        BigInteger f = d - c;
        BigInteger g = d + c;
        BigInteger h = b + a;

        return (Mod(e * f), Mod(g * h), Mod(f * g), Mod(e * h));
    }

    private static byte[] Encode((BigInteger X, BigInteger Y, BigInteger Z, BigInteger T) point)
    {
        BigInteger inverse = Inverse(point.Z);
        BigInteger x = Mod(point.X * inverse);
        BigInteger y = Mod(point.Y * inverse);
        byte[] encoded = ToLittleEndian(y);

        if (!x.IsEven)
        {
            encoded[31] |= 0x80;
        }

        return encoded;
    }

    private static byte[] ToLittleEndian(BigInteger value)
    {
        byte[] bytes = new byte[32];
        value.TryWriteBytes(destination: bytes, bytesWritten: out _, isUnsigned: true, isBigEndian: false);

        return bytes;
    }

    private static BigInteger LittleEndian(ReadOnlySpan<byte> bytes)
    {
        return new(value: bytes, isUnsigned: true, isBigEndian: false);
    }

    private static BigInteger Inverse(BigInteger value)
    {
        return BigInteger.ModPow(value: Mod(value), exponent: P - 2, modulus: P);
    }

    private static BigInteger Mod(BigInteger value)
    {
        BigInteger result = value % P;

        return result.Sign < 0 ? result + P : result;
    }
}
