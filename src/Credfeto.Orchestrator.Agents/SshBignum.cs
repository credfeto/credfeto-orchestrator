using System;

namespace Credfeto.Orchestrator.Agents;

// An mpint as sshbuf_get_bignum2 reads it: a string that is not negative (top bit clear), at most 2048 bytes or 2049
// starting with a zero byte (SSHBUF_MAX_BIGNUM: 16384 bits, plus the zero byte a set top bit needs); the value is what
// is left once every leading zero byte is dropped
internal static class SshBignum
{
    private const int MAX_BIGNUM_BYTES = 16384 / 8;

    public static bool TryRead(ref ReadOnlySpan<byte> data, out ReadOnlySpan<byte> magnitude)
    {
        ReadOnlySpan<byte> start = data;

        if (
            !SshWireReader.TryReadString(data: ref data, value: out magnitude)
            || !magnitude.IsEmpty && (magnitude[0] & 0x80) != 0
            || magnitude.Length > MAX_BIGNUM_BYTES + 1
            || magnitude.Length == MAX_BIGNUM_BYTES + 1 && magnitude[0] != 0
        )
        {
            data = start;
            magnitude = default;

            return false;
        }

        int first = magnitude.IndexOfAnyExcept((byte)0);
        magnitude = first < 0 ? [] : magnitude[first..];

        return true;
    }

    public static int BitLength(ReadOnlySpan<byte> magnitude)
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
