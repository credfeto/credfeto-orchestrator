using System;

namespace Credfeto.Orchestrator.State;

// How bash's test builtin reads each side of an integer comparison (-gt, -ge): legal_number, which takes strtoimax's
// base-10 number (white space, then an optional sign, then at least one digit, all inside intmax_t) followed by nothing
// but white space. Any other text is an "integer expected" error, which makes [ ... ] false (status 2). Shared by
// discord no-work-title and state runaway-backstop
public static class BashTest
{
    // Whether [ "$left" -ge "$right" ] is true: both sides legal numbers and the left one not less than the right
    public static bool IsGreaterOrEqual(string left, string right)
    {
        return TryLegalNumber(text: left, value: out long leftValue)
            && TryLegalNumber(text: right, value: out long rightValue)
            && leftValue >= rightValue;
    }

    // Whether [ "$text" -gt 0 ] is true
    public static bool IsGreaterThanZero(string text)
    {
        return TryLegalNumber(text: text, value: out long value) && value > 0;
    }

    // bash's legal_number: the number text holds, or false where bash would report an integer expression expected
    public static bool TryLegalNumber(string text, out long value)
    {
        value = 0;
        int position = SkipSpace(text: text, position: 0);
        bool negative = false;

        if (position < text.Length && text[position] is '+' or '-')
        {
            negative = text[position] == '-';
            position++;
        }

        int digitsStart = position;
        ulong magnitude = 0;
        bool overflow = false;

        while (position < text.Length && IsDigit(text[position]))
        {
            overflow |= !TryAppendDigit(magnitude: ref magnitude, digit: (uint)(text[position] - '0'));
            position++;
        }

        if (position == digitsStart || overflow || !FitsIn(magnitude: magnitude, negative: negative))
        {
            return false;
        }

        if (SkipSpace(text: text, position: position) != text.Length)
        {
            return false;
        }

        value = negative ? unchecked((long)(0UL - magnitude)) : (long)magnitude;

        return true;
    }

    // What isspace accepts from position on: in the C and UTF-8 locales bash runs in, the six ASCII white space
    // characters. strtoimax skips them before the number, and legal_number after it
    private static int SkipSpace(string text, int position)
    {
        while (position < text.Length && text[position] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')
        {
            position++;
        }

        return position;
    }

    private static bool IsDigit(char character)
    {
        return character is >= '0' and <= '9';
    }

    // Appends one digit, or returns false once the magnitude is past what any intmax_t can hold
    private static bool TryAppendDigit(ref ulong magnitude, uint digit)
    {
        const ulong limit = (ulong)long.MaxValue + 1;

        if (magnitude > (limit - digit) / 10)
        {
            magnitude = limit + 1;

            return false;
        }

        magnitude = magnitude * 10 + digit;

        return true;
    }

    // strtoimax sets ERANGE past INTMAX_MAX, or past -INTMAX_MIN for a negative number
    private static bool FitsIn(ulong magnitude, bool negative)
    {
        return negative ? magnitude <= (ulong)long.MaxValue + 1 : magnitude <= long.MaxValue;
    }
}
