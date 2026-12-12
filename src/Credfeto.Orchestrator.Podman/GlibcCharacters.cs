using System;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.Podman;

// How glibc 2.44 splits a message into characters in a SessionTextLocale, for its regex and for bash's own
// multibyte loops: a byte each with LC_CTYPE C; otherwise UTF-8 as GlibcUtf8 decodes it, the old 4-byte forms up to
// U+1FFFFF and the 5- and 6-byte forms included, where a byte that does not start a character glibc decodes is a
// character of its own that no regex atom matches (not even ".")
public static class GlibcCharacters
{
    // mbrtowc's answer for a byte sequence that is a valid start of a character but stops before its end
    public const int INCOMPLETE = -2;

    // mbrtowc's answer for a byte sequence that cannot start a character
    public const int INVALID = -1;

    // The code point Next gives a byte glibc cannot decode
    public const int UNDECODED = -1;

    private const int MAXIMUM_LENGTH = 6;

    // The length of the character the text starts with and its code point (UNDECODED for a byte that does not start
    // a character glibc decodes)
    public static int Next(ReadOnlySpan<byte> text, SessionTextLocale locale, out int codePoint)
    {
        if (locale is SessionTextLocale.BYTES or SessionTextLocale.ASCII)
        {
            codePoint = text[0];

            return 1;
        }

        int length = GlibcUtf8.Decode(text: text, codePoint: out codePoint);

        if (length == 0)
        {
            codePoint = UNDECODED;

            return 1;
        }

        return length;
    }

    // glibc's mbrtowc with a conversion state that already holds the pending bytes of a character cut short (from an
    // earlier INCOMPLETE): the number of bytes of the text the character takes, INCOMPLETE when pending and the whole
    // text are still only the start of one, or INVALID. bash's ${x,,} reuses one state across its calls, so a
    // sequence cut short by the end of the text is completed from its own continuation bytes (ShellText.ToLower).
    public static int Convert(ReadOnlySpan<byte> pending, ReadOnlySpan<byte> text, out int codePoint)
    {
        codePoint = 0;
        Span<byte> joined = stackalloc byte[MAXIMUM_LENGTH * 2];
        int available = Math.Min(val1: text.Length, val2: MAXIMUM_LENGTH);
        pending.CopyTo(joined);
        text[..available].CopyTo(joined[pending.Length..]);
        ReadOnlySpan<byte> sequence = joined[..(pending.Length + available)];

        int length = SequenceLength(sequence[0]);

        if (length == 0)
        {
            return INVALID;
        }

        for (int index = 1; index < Math.Min(val1: length, val2: sequence.Length); index++)
        {
            if ((sequence[index] & 0xC0) != 0x80)
            {
                return INVALID;
            }
        }

        if (sequence.Length < length)
        {
            return INCOMPLETE;
        }

        return GlibcUtf8.Decode(text: sequence[..length], codePoint: out codePoint) == 0
            ? INVALID
            : length - pending.Length;
    }

    // The UTF-8 bytes of a code point up to U+7FFFFFFF, in the long forms glibc's wcrtomb writes above U+10FFFF
    public static int Encode(int codePoint, Span<byte> destination)
    {
        if (codePoint < 0x80)
        {
            destination[0] = (byte)codePoint;

            return 1;
        }

        int length = codePoint switch
        {
            < 0x800 => 2,
            < 0x10000 => 3,
            < 0x200000 => 4,
            < 0x4000000 => 5,
            _ => 6,
        };

        destination[0] = (byte)(LeadMarker(length) | (codePoint >> (6 * (length - 1))));

        for (int index = 1; index < length; index++)
        {
            destination[index] = (byte)(0x80 | ((codePoint >> (6 * (length - 1 - index))) & 0x3F));
        }

        return length;
    }

    private static int LeadMarker(int length)
    {
        return length switch
        {
            2 => 0xC0,
            3 => 0xE0,
            4 => 0xF0,
            5 => 0xF8,
            _ => 0xFC,
        };
    }

    // The length of the character a byte starts, 0 for one that cannot start a character
    private static int SequenceLength(byte lead)
    {
        return lead switch
        {
            < 0x80 => 1,
            >= 0xC2 and <= 0xDF => 2,
            >= 0xE0 and <= 0xEF => 3,
            >= 0xF0 and <= 0xF7 => 4,
            >= 0xF8 and <= 0xFB => 5,
            0xFC or 0xFD => 6,
            _ => 0,
        };
    }
}
