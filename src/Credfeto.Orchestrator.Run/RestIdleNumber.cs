using System;

namespace Credfeto.Orchestrator.Run;

// How bash's [ a -lt b ] reads a number (bash's legal_number, for PullRequestRest's idle budget, slice 124 of ~128 of
// #252): blanks and C-locale white space before it, an optional sign, decimal digits that fit in 64 bits, then only
// spaces or tabs
internal static class RestIdleNumber
{
    // The number, or null where bash's test prints "integer expression expected" and returns 2
    public static long? Read(ReadOnlySpan<byte> text)
    {
        int at = 0;

        while (at < text.Length && IsSpace(text[at]))
        {
            ++at;
        }

        bool negative = at < text.Length && text[at] == (byte)'-';

        if (at < text.Length && text[at] is (byte)'-' or (byte)'+')
        {
            ++at;
        }

        int start = at;
        Int128 value = 0;

        while (at < text.Length && text[at] is >= (byte)'0' and <= (byte)'9')
        {
            int digit = text[at] - '0';
            value = value * 10 + digit;

            if (value > (Int128)long.MaxValue + 1)
            {
                return null;
            }

            ++at;
        }

        return at == start || !OnlyBlanks(text[at..]) ? null : Signed(value: value, negative: negative);
    }

    private static long? Signed(Int128 value, bool negative)
    {
        Int128 signed = negative ? -value : value;

        return signed > long.MaxValue ? null : (long)signed;
    }

    private static bool OnlyBlanks(ReadOnlySpan<byte> rest)
    {
        foreach (byte b in rest)
        {
            if (b is not ((byte)' ' or (byte)'\t'))
            {
                return false;
            }
        }

        return true;
    }

    // isspace in the C locale
    private static bool IsSpace(byte b)
    {
        return b is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\v' or (byte)'\f' or (byte)'\r';
    }
}
