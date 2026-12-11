using System;
using System.Numerics;

namespace Credfeto.Orchestrator.Agents;

// An ECDSA CA's signature as OpenSSH 10.6p2's ssh_ecdsa_verify reads it: a C string that is the CA's own type name
// (ecdsa-sha2-nistp256 and so on), then a string holding the mpints r and s (sshbuf_get_bignum2: SshBignum) and
// nothing after them, and nothing after that string. The certificate is hashed with SHA-256, SHA-384 or SHA-512 for
// P-256, P-384 or P-521 (no digest is longer than its curve's order, so none is cut short), and checked as OpenSSL
// 4.1.1's ossl_ecdsa_simple_verify_sig does (Holds): r and s each in [1, n - 1]; w = s^-1 mod n; X = (e w mod n) G +
// (r w mod n) Q; it holds when X is not the point at infinity and X's x mod n is r.
internal static class SshEcdsaSignature
{
    public static bool Verify(
        SshEcdsaCurve curve,
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> signed
    )
    {
        return SshEcdsaKey.TryRead(data: ref key, curve: curve, point: out ReadOnlySpan<byte> point)
            && SshWireReader.TryReadCString(data: ref signature, value: out ReadOnlySpan<byte> type)
            && curve.IsSignatureType(type)
            && SshWireReader.TryReadString(data: ref signature, value: out ReadOnlySpan<byte> numbers)
            && signature.IsEmpty
            && Holds(curve: curve, point: point, numbers: numbers, message: signed);
    }

    // Whether the mpints r and s, with nothing after them, are a signature by the key at the point (one
    // SshEcdsaKey read) over the message, hashed with the curve's digest
    public static bool Holds(
        SshEcdsaCurve curve,
        ReadOnlySpan<byte> point,
        ReadOnlySpan<byte> numbers,
        ReadOnlySpan<byte> message
    )
    {
        if (
            !SshBignum.TryRead(data: ref numbers, magnitude: out ReadOnlySpan<byte> r)
            || !SshBignum.TryRead(data: ref numbers, magnitude: out ReadOnlySpan<byte> s)
            || !numbers.IsEmpty
        )
        {
            return false;
        }

        return Holds(
            curve: curve,
            q: curve.Point(point),
            r: Unsigned(r),
            s: Unsigned(s),
            e: Unsigned(curve.Hash(message))
        );
    }

    private static bool Holds(SshEcdsaCurve curve, SshEcdsaPoint q, BigInteger r, BigInteger s, BigInteger e)
    {
        BigInteger n = curve.Order;

        if (r.IsZero || r >= n || s.IsZero || s >= n)
        {
            return false;
        }

        // n is prime, so s^(n - 2) is the inverse of s
        BigInteger w = BigInteger.ModPow(value: s, exponent: n - 2, modulus: n);
        SshEcdsaPoint x = curve.Generator.Multiply(e * w % n).Add(q.Multiply(r * w % n));

        return !x.IsInfinity && x.AffineX() % n == r;
    }

    private static BigInteger Unsigned(ReadOnlySpan<byte> bytes)
    {
        return new(value: bytes, isUnsigned: true, isBigEndian: true);
    }
}
