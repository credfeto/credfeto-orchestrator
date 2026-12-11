using System;

namespace Credfeto.Orchestrator.Agents;

// An RSA public key as ssh_rsa_deserialize_public reads it: the exponent then the modulus, each an mpint that
// sshbuf_get_bignum2 accepts, and a modulus of at least 1024 bits. OpenSSL takes any exponent (0, 1, even, longer than
// the modulus) and any modulus that long (even included).
internal static class SshRsaKey
{
    // SSHBUF_MAX_BIGNUM: 16384 bits, plus the zero byte a set top bit needs
    private const int MAX_BIGNUM_BYTES = 16384 / 8;
    private const int MIN_MODULUS_BITS = 1024;

    public static bool TryRead(ref ReadOnlySpan<byte> data)
    {
        return TryReadBignum(data: ref data, magnitude: out _)
            && TryReadBignum(data: ref data, magnitude: out ReadOnlySpan<byte> modulus)
            && BitLength(modulus) >= MIN_MODULUS_BITS;
    }

    // A string that is not negative (top bit clear), at most 2048 bytes or 2049 starting with a zero byte; the value is
    // what is left once every leading zero byte is dropped
    private static bool TryReadBignum(ref ReadOnlySpan<byte> data, out ReadOnlySpan<byte> magnitude)
    {
        if (
            !SshWireReader.TryReadString(data: ref data, value: out magnitude)
            || !magnitude.IsEmpty && (magnitude[0] & 0x80) != 0
            || magnitude.Length > MAX_BIGNUM_BYTES + 1
            || magnitude.Length == MAX_BIGNUM_BYTES + 1 && magnitude[0] != 0
        )
        {
            return false;
        }

        int first = magnitude.IndexOfAnyExcept((byte)0);
        magnitude = first < 0 ? [] : magnitude[first..];

        return true;
    }

    private static int BitLength(ReadOnlySpan<byte> magnitude)
    {
        if (magnitude.IsEmpty)
        {
            return 0;
        }

        int top = magnitude[0];
        int bits = (magnitude.Length - 1) * 8;

        while (top != 0)
        {
            bits++;
            top >>= 1;
        }

        return bits;
    }
}
