using System;
using System.Collections.Generic;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.Podman;

// The few shell operations on a message the heuristics use, as bash 5.3 runs them over glibc 2.44 in a
// SessionTextLocale. With LC_CTYPE C (and for the ASCII text the ASCII locales take) bash works byte by byte:
// ${text,,} lower-cases A to Z only, and [[:space:]] is tab, newline, vertical tab, form feed, carriage return and
// space. In a UTF-8 locale ${text,,} is bash's sh_modcase (ToLower) and [[:space:]] is iswspace (GlibcCaseMapping).
public static class ShellText
{
    public static byte ToLowerAscii(byte value)
    {
        return value is >= (byte)'A' and <= (byte)'Z' ? (byte)(value + ('a' - 'A')) : value;
    }

    public static byte[] ToLowerAscii(ReadOnlySpan<byte> text)
    {
        byte[] lowered = new byte[text.Length];

        for (int index = 0; index < text.Length; index++)
        {
            lowered[index] = ToLowerAscii(text[index]);
        }

        return lowered;
    }

    // ${text,,} in the locale. In a UTF-8 locale bash's sh_modcase converts each character with mbrtowc, writes
    // towlower of it with wcrtomb, and copies a byte mbrtowc refuses (or finds cut short) as it is, then steps on with
    // mbrlen; both calls share one conversion state, which a cut-short call leaves holding the bytes it saw and a
    // refused step puts back. So a sequence cut short by the end of the text (E2 82) comes out as its lead byte, then
    // the character completed from its own continuation bytes (E2 82 82), then any bytes left over (probed against
    // bash over every lead byte with up to five continuation bytes after it).
    public static byte[] ToLower(ReadOnlySpan<byte> text, SessionTextLocale locale)
    {
        if (locale is SessionTextLocale.BYTES or SessionTextLocale.ASCII)
        {
            return ToLowerAscii(text);
        }

        List<byte> lowered = [];
        Span<byte> pending = stackalloc byte[8];
        Span<byte> encoded = stackalloc byte[8];
        int pendingLength = 0;
        int start = 0;

        while (start < text.Length)
        {
            ReadOnlySpan<byte> rest = text[start..];
            int converted = GlibcCharacters.Convert(
                pending: pending[..pendingLength],
                text: rest,
                codePoint: out int codePoint
            );

            if (converted == GlibcCharacters.INCOMPLETE)
            {
                lowered.Add(rest[0]);
                rest.CopyTo(pending[pendingLength..]);
                pendingLength += rest.Length;
            }
            else if (converted == GlibcCharacters.INVALID)
            {
                lowered.Add(rest[0]);
                pendingLength = 0;
            }
            else
            {
                int length = GlibcCharacters.Encode(
                    codePoint: GlibcCaseMapping.ToLower(codePoint),
                    destination: encoded
                );
                lowered.AddRange(encoded[..length]);
                pendingLength = 0;
            }

            start += Advance(rest: rest, pending: pending, pendingLength: ref pendingLength);
        }

        return [.. lowered];
    }

    public static bool IsSpace(byte value)
    {
        return value is (byte)' ' or >= (byte)'\t' and <= (byte)'\r';
    }

    // The text without leading or trailing [[:space:]] characters, as review_result_marker trims a line. In a UTF-8
    // locale bash matches by character only when the whole line decodes, and by byte (where only ASCII spaces are
    // spaces) otherwise; null for a line that does not decode, as what is left of it then still holds a byte that is
    // not ASCII, so it cannot equal an ASCII marker.
    public static byte[]? Trim(ReadOnlySpan<byte> text, SessionTextLocale locale)
    {
        if (locale is SessionTextLocale.BYTES or SessionTextLocale.ASCII)
        {
            return [.. Trim(text)];
        }

        if (!GlibcUtf8.IsValid(text))
        {
            return null;
        }

        int start = 0;

        while (start < text.Length)
        {
            int length = GlibcUtf8.Decode(text: text[start..], codePoint: out int codePoint);

            if (!GlibcCaseMapping.IsSpace(codePoint))
            {
                break;
            }

            start += length;
        }

        int end = start;
        int position = start;

        while (position < text.Length)
        {
            int length = GlibcUtf8.Decode(text: text[position..], codePoint: out int codePoint);
            position += length;

            if (!GlibcCaseMapping.IsSpace(codePoint))
            {
                end = position;
            }
        }

        return text[start..end].ToArray();
    }

    public static ReadOnlySpan<byte> Trim(ReadOnlySpan<byte> text)
    {
        int start = 0;

        while (start < text.Length && IsSpace(text[start]))
        {
            start++;
        }

        int end = text.Length;

        while (end > start && IsSpace(text[end - 1]))
        {
            end--;
        }

        return text[start..end];
    }

    // bash's ADVANCE_CHAR after each character of ${text,,}: one byte for ASCII, else mbrlen with the shared state,
    // which a refused or cut-short answer puts back and which then steps one byte
    private static int Advance(ReadOnlySpan<byte> rest, Span<byte> pending, ref int pendingLength)
    {
        if (rest[0] < 0x80)
        {
            return 1;
        }

        int length = GlibcCharacters.Convert(pending: pending[..pendingLength], text: rest, codePoint: out _);

        if (length < 0)
        {
            return 1;
        }

        pendingLength = 0;

        return length;
    }
}
