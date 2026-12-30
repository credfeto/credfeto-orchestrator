using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// The grep and sed the run's pull-request path ran as GNU grep 3.12 and sed 4.10 (slice 131 of 141 of #252), matched
// in this process over the same input
public static class RunGrepMatches
{
    private const byte NEW_LINE = (byte)'\n';

    private const byte CLOSE = (byte)')';

    private static ReadOnlySpan<byte> Opening => "**Overall ("u8;

    private static ReadOnlySpan<byte> Middle => ")** | **"u8;

    private static ReadOnlySpan<byte> Closing => "%**"u8;

    // grep -q '^<word>$': whether a line is the word. A NUL makes the input binary, and grep then ends a line at each
    // NUL as well as at each newline; the last line counts without its newline
    public static bool HasLine(ReadOnlySpan<byte> text, ReadOnlySpan<byte> word)
    {
        ReadOnlySpan<byte> rest = text;

        while (true)
        {
            int end = rest.IndexOfAny(NEW_LINE, (byte)0);
            ReadOnlySpan<byte> line = end < 0 ? rest : rest[..end];

            if (line.SequenceEqual(word))
            {
                return true;
            }

            if (end < 0)
            {
                return false;
            }

            rest = rest[(end + 1)..];
        }
    }

    // grep -oE '\*\*Overall \([^)]+\)\*\* \| \*\*[0-9]+(\.[0-9]+)?%\*\*' piped into
    // sed -E 's/\*\*Overall \(([^)]+)\)\*\* \| \*\*([0-9.]+%)\*\*/\1 \2/': each match's label and percentage as
    // "<label> <percentage>", in order. grep takes each line's leftmost match and goes on after it; [0-9] is the ASCII
    // digits in every locale. In a UTF-8 locale [^)] takes a character, not a byte that is not one, so a label holding
    // a sequence glibc does not decode (an overlong form, a surrogate, a cut or stray byte, FE or FF) does not match;
    // in C every byte is one. sed, in the same locale, takes back the label and percentage grep printed.
    public static IReadOnlyList<byte[]> Coverage(ReadOnlySpan<byte> content, bool utf8)
    {
        List<byte[]> summaries = [];
        ReadOnlySpan<byte> rest = content;

        while (true)
        {
            int newline = rest.IndexOf(NEW_LINE);
            ReadOnlySpan<byte> line = newline < 0 ? rest : rest[..newline];
            AddMatches(line: line, utf8: utf8, summaries: summaries);

            if (newline < 0)
            {
                return summaries;
            }

            rest = rest[(newline + 1)..];
        }
    }

    private static void AddMatches(ReadOnlySpan<byte> line, bool utf8, List<byte[]> summaries)
    {
        int start = 0;

        while (start < line.Length)
        {
            int found = line[start..].IndexOf(Opening);

            if (found < 0)
            {
                return;
            }

            int at = start + found;
            int end = MatchAt(line: line, at: at, utf8: utf8, summaries: summaries);
            start = end < 0 ? at + 1 : end;
        }
    }

    // The end of the match that starts at at, after adding its summary, or -1 when none starts there
    private static int MatchAt(ReadOnlySpan<byte> line, int at, bool utf8, List<byte[]> summaries)
    {
        int label = at + Opening.Length;
        int close = LabelEnd(line: line, start: label, utf8: utf8);

        if (close <= label || !line[close..].StartsWith(Middle))
        {
            return -1;
        }

        int number = close + Middle.Length;
        int end = NumberEnd(line: line, start: number);

        if (end < 0)
        {
            return -1;
        }

        ReadOnlySpan<byte> name = line[label..close];
        ReadOnlySpan<byte> percentage = line[number..(end + 1)];
        summaries.Add([.. name, (byte)' ', .. percentage]);

        return end + Closing.Length;
    }

    // Where [^)]+ stops: the index of the first ")", or -1 when there is none or a byte the locale cannot take is
    // before it
    private static int LabelEnd(ReadOnlySpan<byte> line, int start, bool utf8)
    {
        int index = start;

        while (index < line.Length)
        {
            byte current = line[index];

            if (current == CLOSE)
            {
                return index;
            }

            int length = utf8 && current >= 0x80 ? CharacterLength(line[index..]) : 1;

            if (length == 0)
            {
                return -1;
            }

            index += length;
        }

        return -1;
    }

    // Where [0-9]+(\.[0-9]+)?%\*\* puts its "%", or -1 when it does not match at start
    private static int NumberEnd(ReadOnlySpan<byte> line, int start)
    {
        int whole = DigitsEnd(line: line, start: start);

        if (whole == start)
        {
            return -1;
        }

        int end = whole;

        if (end < line.Length && line[end] == (byte)'.')
        {
            int fraction = DigitsEnd(line: line, start: end + 1);

            if (fraction == end + 1)
            {
                return -1;
            }

            end = fraction;
        }

        return line[end..].StartsWith(Closing) ? end : -1;
    }

    private static int DigitsEnd(ReadOnlySpan<byte> line, int start)
    {
        int index = start;

        while (index < line.Length && line[index] is >= (byte)'0' and <= (byte)'9')
        {
            ++index;
        }

        return index;
    }

    // The length of the character glibc's UTF-8 decoder takes at the start of the bytes, or 0 for an encoding error:
    // it takes the old forms of up to six bytes (to U+7FFFFFFF), but not an overlong form or a surrogate
    private static int CharacterLength(ReadOnlySpan<byte> bytes)
    {
        (int length, long smallest) = bytes[0] switch
        {
            >= 0xC2 and <= 0xDF => (2, 0x80L),
            >= 0xE0 and <= 0xEF => (3, 0x800L),
            >= 0xF0 and <= 0xF7 => (4, 0x10000L),
            >= 0xF8 and <= 0xFB => (5, 0x200000L),
            >= 0xFC and <= 0xFD => (6, 0x4000000L),
            _ => (0, 0L),
        };

        if (length == 0 || bytes.Length < length)
        {
            return 0;
        }

        long value = bytes[0] & (0x7F >> length);

        for (int index = 1; index < length; ++index)
        {
            if ((bytes[index] & 0xC0) != 0x80)
            {
                return 0;
            }

            value = (value << 6) | (long)(bytes[index] & 0x3F);
        }

        bool surrogate = value is >= 0xD800 and <= 0xDFFF;

        return value < smallest || surrogate ? 0 : length;
    }
}
