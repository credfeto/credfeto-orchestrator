using System;
using System.Text;

namespace Credfeto.Orchestrator.Jq;

// How jq 1.8.2 turns bytes into a string: every sequence that is not UTF-8 becomes one U+FFFD, exactly where and as
// often as jq puts one (jvp_utf8_next and jvp_string_copy_replace_bad in jv_unicode.c and jv.c). Text that is UTF-8
// comes back unchanged, a U+FFFD it holds included.
public static class JqUtf8
{
    // The longest raw-input read jq makes before it looks for the end of a cut character: fgets into its 4096-byte
    // buffer, less the 4 bytes it keeps for the rest of that character, less fgets' NUL (util.c)
    public const int RawReadLength = 4091;

    private const int CONTINUATION = -1;
    private const int INVALID = 0;
    private const int REPLACEMENT = 0xFFFD;
    private const int LAST_CODE_POINT = 0x10FFFF;

    // jq's --arg, and any one piece of text jq turns into a string at once
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        StringBuilder text = new(bytes.Length);
        int index = 0;

        while (index < bytes.Length)
        {
            index += Next(bytes: bytes, index: index, codePoint: out int codePoint);
            text.Append(Rune.IsValid(codePoint) ? new Rune(codePoint) : new Rune(REPLACEMENT));
        }

        return text.ToString();
    }

    // jq -R's input (as jq -Rs reads it): jq reads raw input a line or RawReadLength bytes at a time, reads on to the
    // end of a character a read cut, and turns each read into a string by itself, so a sequence that is not UTF-8 at
    // the end of a read is cut there. A NUL byte is kept as U+0000 (jq finds a read's end by its newline, or at the
    // end of the input by the NUL fgets wrote after the bytes, in a buffer it filled with 0xFF first)
    public static string DecodeRawInput(ReadOnlySpan<byte> bytes)
    {
        StringBuilder text = new(bytes.Length);
        int start = 0;

        while (start < bytes.Length)
        {
            int length = RawReadAt(bytes: bytes, start: start);
            text.Append(Decode(bytes.Slice(start: start, length: length)));
            start += length;
        }

        return text.ToString();
    }

    // Whether jq would take the bytes as they are, with nothing replaced
    public static bool IsValid(ReadOnlySpan<byte> bytes)
    {
        int index = 0;

        while (index < bytes.Length)
        {
            index += Next(bytes: bytes, index: index, codePoint: out int codePoint);

            if (!Rune.IsValid(codePoint))
            {
                return false;
            }
        }

        return true;
    }

    // How many bytes jq's raw read starting at start takes: through the next newline, else RawReadLength bytes and
    // then the bytes the character they cut still needs (or all that is left)
    private static int RawReadAt(ReadOnlySpan<byte> bytes, int start)
    {
        ReadOnlySpan<byte> rest = bytes[start..];
        int newline = rest[..Math.Min(val1: rest.Length, val2: RawReadLength)].IndexOf((byte)'\n');

        if (newline >= 0)
        {
            return newline + 1;
        }

        if (rest.Length <= RawReadLength)
        {
            return rest.Length;
        }

        int missing = MissingAtEnd(rest[..RawReadLength]);

        return RawReadLength + Math.Min(val1: missing, val2: rest.Length - RawReadLength);
    }

    // jvp_utf8_backtrack: how many bytes the last character of the read still needs, 0 when it is whole or when the
    // bytes before it are not a character's start
    private static int MissingAtEnd(ReadOnlySpan<byte> read)
    {
        int index = read.Length - 1;
        int seen = 1;
        int length;

        while ((length = CodingLength(read[index])) == CONTINUATION && index > 0)
        {
            index--;
            seen++;
        }

        return length is INVALID or CONTINUATION || length < seen ? 0 : length - seen;
    }

    // jvp_utf8_next: the number of bytes the next character (or the sequence jq replaces with one U+FFFD) takes, and
    // its code point, or -1 when jq replaces it
    private static int Next(ReadOnlySpan<byte> bytes, int index, out int codePoint)
    {
        byte first = bytes[index];

        if (first < 0x80)
        {
            codePoint = first;

            return 1;
        }

        int length = CodingLength(first);
        codePoint = -1;

        if (length is INVALID or CONTINUATION)
        {
            return 1;
        }

        if (length > bytes.Length - index)
        {
            return bytes.Length - index;
        }

        int value = first & (0xFF >> (length + 1));

        for (int offset = 1; offset < length; offset++)
        {
            byte next = bytes[index + offset];

            if (CodingLength(next) != CONTINUATION)
            {
                return offset;
            }

            value = (value << 6) | (next & 0x3F);
        }

        codePoint = IsInRange(value: value, length: length) ? value : -1;

        return length;
    }

    // Not overlong, not a surrogate and not past U+10FFFF
    private static bool IsInRange(int value, int length)
    {
        int first = length switch
        {
            2 => 0x80,
            3 => 0x800,
            _ => 0x10000,
        };

        bool surrogate = value is >= 0xD800 and <= 0xDFFF;

        return value >= first && !surrogate && value <= LAST_CODE_POINT;
    }

    // utf8_coding_length: the length a lead byte starts, CONTINUATION for 80-BF, INVALID for C0, C1 and F5-FF
    private static int CodingLength(byte value)
    {
        return value switch
        {
            < 0x80 => 1,
            < 0xC0 => CONTINUATION,
            < 0xC2 => INVALID,
            < 0xE0 => 2,
            < 0xF0 => 3,
            < 0xF5 => 4,
            _ => INVALID,
        };
    }
}
