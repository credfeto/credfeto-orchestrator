using System;

namespace Credfeto.Orchestrator.Git;

// UTF-8 as glibc 2.44's mbrtowc decodes it, which is how its regex splits a string into characters in a UTF-8 locale.
// It takes the old long forms too: a 4-byte sequence up to U+1FFFFF (lead F0-F7), 5 bytes (F8-FB) and 6 bytes
// (FC-FD) up to U+7FFFFFFF. It refuses overlong forms (C0 80, E0 80 80 ...), surrogates (ED A0 80 to ED BF BF), a
// stray continuation byte, FE and FF, and a sequence cut short by a byte that is not a continuation or by the end of
// the text. The regex then takes the first byte of a refused sequence as a character of its own that no bracket
// expression matches, and goes on from the next byte.
public static class GlibcUtf8
{
    // The length of the character the text starts with, and its code point; 0 when glibc refuses it
    public static int Decode(ReadOnlySpan<byte> text, out int codePoint)
    {
        codePoint = 0;

        if (text.IsEmpty)
        {
            return 0;
        }

        byte lead = text[0];

        if (lead < 0x80)
        {
            codePoint = lead;

            return 1;
        }

        (int length, int value, int smallest) = Lead(lead);

        if (length == 0 || text.Length < length)
        {
            return 0;
        }

        for (int index = 1; index < length; index++)
        {
            byte next = text[index];

            if ((next & 0xC0) != 0x80)
            {
                return 0;
            }

            value = (value << 6) | (next & 0x3F);
        }

        if (value < smallest || value is >= 0xD800 and <= 0xDFFF)
        {
            return 0;
        }

        codePoint = value;

        return length;
    }

    // Whether every byte of the text is part of a character glibc decodes
    public static bool IsValid(ReadOnlySpan<byte> text)
    {
        while (!text.IsEmpty)
        {
            int length = Decode(text: text, codePoint: out _);

            if (length == 0)
            {
                return false;
            }

            text = text[length..];
        }

        return true;
    }

    // The sequence length a lead byte starts, its value bits, and the smallest code point that length may hold (a
    // smaller one is overlong); length 0 for a byte that cannot start a sequence
    private static (int Length, int Value, int Smallest) Lead(byte lead)
    {
        return lead switch
        {
            >= 0xC2 and <= 0xDF => (2, lead & 0x1F, 0x80),
            >= 0xE0 and <= 0xEF => (3, lead & 0x0F, 0x800),
            >= 0xF0 and <= 0xF7 => (4, lead & 0x07, 0x10000),
            >= 0xF8 and <= 0xFB => (5, lead & 0x03, 0x200000),
            0xFC or 0xFD => (6, lead & 0x01, 0x4000000),
            _ => (0, 0, 0),
        };
    }
}
