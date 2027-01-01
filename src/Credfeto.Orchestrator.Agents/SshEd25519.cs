using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Security.Cryptography;

namespace Credfeto.Orchestrator.Agents;

// Verifies an ed25519 signature as OpenSSL 4.1.1's ossl_ed25519_verify does with no context (the EVP_DigestVerify
// OpenSSH 10.6p2's crypto_sign_ed25519_verify_detached calls): S, the signature's last 32 bytes read little endian,
// must be less than L; the public key A decodes as ge_frombytes_vartime decodes it (y is the bytes with the top bit
// cleared, taken mod p, so a y of p or more is accepted; it fails only when x^2 = (y^2 - 1) / (d y^2 + 1) has no
// root; x is negated when its lowest bit is not the top bit, so x = 0 with the top bit set is accepted); then
// h = SHA-512(R || A as given || message) mod L, and the signature holds only when the canonical encoding of
// [S]B + [h](-A) (no cofactor) is R byte for byte, so a non-canonical R never matches
public static class SshEd25519
{
    public const int KeyBytes = 32;
    public const int SignatureBytes = 64;

    private static readonly BigInteger L =
        (BigInteger.One << 252) + SshEdwardsPoint.Parse("27742317777372353535851937790883648493");

    private static readonly BigInteger SqrtMinusOne = BigInteger.ModPow(
        value: 2,
        exponent: (SshEdwardsPoint.P - 1) / 4,
        modulus: SshEdwardsPoint.P
    );

    // B: y = 4/5, x even
    private static readonly SshEdwardsPoint Base = DecodeBase();

    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> message)
    {
        if (publicKey.Length != KeyBytes || signature.Length != SignatureBytes)
        {
            return false;
        }

        ReadOnlySpan<byte> r = signature[..KeyBytes];
        BigInteger s = LittleEndian(signature[KeyBytes..]);

        if (s >= L || !TryDecode(encoded: publicKey, point: out SshEdwardsPoint? a))
        {
            return false;
        }

        BigInteger h = LittleEndian(SHA512.HashData([.. r, .. publicKey, .. message])) % L;
        SshEdwardsPoint check = Base.Multiply(s).Add(a.Negate().Multiply(h));

        return r.SequenceEqual(check.Encode());
    }

    // The public key of a 32-byte seed as RFC 8032 derives it (and OpenSSL with it): the seed's SHA-512, its first
    // half clamped, times B
    internal static byte[] PublicKey(ReadOnlySpan<byte> seed)
    {
        byte[] hash = SHA512.HashData(seed);
        hash[0] &= 248;
        hash[31] &= 127;
        hash[31] |= 64;

        return Base.Multiply(LittleEndian(hash.AsSpan(start: 0, length: KeyBytes))).Encode();
    }

    private static bool TryDecode(ReadOnlySpan<byte> encoded, [NotNullWhen(true)] out SshEdwardsPoint? point)
    {
        Span<byte> bytes = stackalloc byte[KeyBytes];
        encoded.CopyTo(bytes);
        bool odd = (bytes[^1] & 0x80) != 0;
        bytes[^1] &= 0x7f;

        BigInteger y = SshEdwardsPoint.Mod(LittleEndian(bytes));
        BigInteger u = SshEdwardsPoint.Mod(y * y - 1);
        BigInteger v = SshEdwardsPoint.Mod(SshEdwardsPoint.D * y * y + 1);
        BigInteger square = SshEdwardsPoint.Mod(u * SshEdwardsPoint.Inverse(v));
        BigInteger x = BigInteger.ModPow(
            value: square,
            exponent: (SshEdwardsPoint.P + 3) / 8,
            modulus: SshEdwardsPoint.P
        );

        if (SshEdwardsPoint.Mod(x * x - square) != BigInteger.Zero)
        {
            x = SshEdwardsPoint.Mod(x * SqrtMinusOne);
        }

        if (SshEdwardsPoint.Mod(x * x - square) != BigInteger.Zero)
        {
            point = null;

            return false;
        }

        point = SshEdwardsPoint.FromAffine(x: x.IsEven == odd ? -x : x, y: y);

        return true;
    }

    private static SshEdwardsPoint DecodeBase()
    {
        byte[] encoded = new byte[KeyBytes];
        Array.Fill(array: encoded, value: (byte)0x66);
        encoded[0] = 0x58;

        return TryDecode(encoded: encoded, point: out SshEdwardsPoint? point)
            ? point
            : throw new InvalidOperationException("The base point does not decode");
    }

    private static BigInteger LittleEndian(ReadOnlySpan<byte> bytes)
    {
        return new(value: bytes, isUnsigned: true, isBigEndian: false);
    }
}
