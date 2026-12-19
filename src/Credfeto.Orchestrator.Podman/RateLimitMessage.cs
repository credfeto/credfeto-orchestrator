using System;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.Podman;

// parse_reset_time's [[ "${result_text}" =~ $regex ]] for
// resets (([A-Z][a-z]{2} [0-9]+), )?([0-9]+)(:[0-9]+)?(am|pm) \(([^)]+)\)
// as glibc 2.44's regexec matches it (case-sensitive) in the caller's locale (SessionTextLocale): the leftmost match,
// split into its groups. No part of the pattern can match more than one way at a given start (a digit run is always
// followed by a character that is no digit, and [^)]+ stops at the first ")"), so the first "resets " at which the
// rest matches gives the match and its groups. Characters: with LC_CTYPE C every byte is one; in a UTF-8 locale they
// are what glibc decodes (GlibcUtf8), a byte it refuses being one character no bracket takes. [A-Z], [a-z] and [0-9]
// take only ASCII with LC_CTYPE C or a C or C.UTF-8 collation; with an English collation [0-9] also takes
// EnglishCharacterRanges' digits, and [A-Z] and [a-z] between them its letters (probed: 885 and 1,341 of its 2,226),
// so a non-ASCII letter tested against either is refused rather than guessed at. [^)] takes every character but ")".
internal static class RateLimitMessage
{
    private const byte CLOSE = (byte)')';

    private static ReadOnlySpan<byte> Resets => "resets "u8;

    // The groups of the leftmost match, or null when the message does not match
    public static RateLimitReset? Find(ReadOnlySpan<byte> text, SessionTextLocale locale)
    {
        int offset = 0;

        while (offset <= text.Length)
        {
            int found = text[offset..].IndexOf(Resets);

            if (found < 0)
            {
                return null;
            }

            int start = offset + found;

            if (MatchAt(text: text, position: start + Resets.Length, locale: locale) is { } reset)
            {
                return reset;
            }

            offset = start + 1;
        }

        return null;
    }

    private static RateLimitReset? MatchAt(ReadOnlySpan<byte> text, int position, SessionTextLocale locale)
    {
        int at = position;
        byte[]? word = null;
        byte[]? day = null;

        if (Takes(text: text, position: at, locale: locale, range: Range.UPPER, length: out int first))
        {
            if (!TryDate(text: text, at: ref at, first: first, locale: locale, word: out word, day: out day))
            {
                return null;
            }
        }

        int hourStart = at;
        at = Digits(text: text, position: at, locale: locale);

        if (at == hourStart)
        {
            return null;
        }

        byte[] hour = text[hourStart..at].ToArray();
        byte[]? minutes = Minutes(text: text, at: ref at, locale: locale);

        if (Meridian(text: text, position: at) is not { } pm || !text[(at + 2)..].StartsWith(" ("u8))
        {
            return null;
        }

        at += 4;

        return Zone(text: text, position: at, locale: locale) is { } zone
            ? new(Word: word, Day: day, Hour: hour, Minutes: minutes, Pm: pm, Zone: zone)
            : null;
    }

    // ([A-Z][a-z]{2} [0-9]+), after the [A-Z] character of the given length at
    private static bool TryDate(
        ReadOnlySpan<byte> text,
        ref int at,
        int first,
        SessionTextLocale locale,
        out byte[]? word,
        out byte[]? day
    )
    {
        word = null;
        day = null;
        int start = at;
        at += first;

        for (int letter = 0; letter < 2; letter++)
        {
            if (!Takes(text: text, position: at, locale: locale, range: Range.LOWER, length: out int length))
            {
                return false;
            }

            at += length;
        }

        if (at >= text.Length || text[at] != (byte)' ')
        {
            return false;
        }

        int dayStart = at + 1;
        int dayEnd = Digits(text: text, position: dayStart, locale: locale);

        if (dayEnd == dayStart || !text[dayEnd..].StartsWith(", "u8))
        {
            return false;
        }

        word = text[start..at].ToArray();
        day = text[dayStart..dayEnd].ToArray();
        at = dayEnd + 2;

        return true;
    }

    // (:[0-9]+)? at, the digits after the colon, or null (at left alone) when it does not match there
    private static byte[]? Minutes(ReadOnlySpan<byte> text, ref int at, SessionTextLocale locale)
    {
        if (at >= text.Length || text[at] != (byte)':')
        {
            return null;
        }

        int end = Digits(text: text, position: at + 1, locale: locale);

        if (end == at + 1)
        {
            return null;
        }

        byte[] minutes = text[(at + 1)..end].ToArray();
        at = end;

        return minutes;
    }

    // (am|pm) at: false for am, true for pm, null for neither
    private static bool? Meridian(ReadOnlySpan<byte> text, int position)
    {
        ReadOnlySpan<byte> rest = text[position..];

        if (rest.StartsWith("am"u8))
        {
            return false;
        }

        return rest.StartsWith("pm"u8) ? true : null;
    }

    // ([^)]+)\) at: the characters before the first ")", or null when there is none, or a character [^)] does not
    // take comes first
    private static byte[]? Zone(ReadOnlySpan<byte> text, int position, SessionTextLocale locale)
    {
        int at = position;

        while (at < text.Length && text[at] != CLOSE)
        {
            if (Decode(text: text, position: at, locale: locale, codePoint: out _) is not { } length)
            {
                return null;
            }

            at += length;
        }

        return at > position && at < text.Length ? text[position..at].ToArray() : null;
    }

    // The end of the run of [0-9] characters at
    private static int Digits(ReadOnlySpan<byte> text, int position, SessionTextLocale locale)
    {
        int at = position;

        while (Takes(text: text, position: at, locale: locale, range: Range.DIGIT, length: out int length))
        {
            at += length;
        }

        return at;
    }

    // Whether the range takes the character at, and its length in bytes
    private static bool Takes(
        ReadOnlySpan<byte> text,
        int position,
        SessionTextLocale locale,
        Range range,
        out int length
    )
    {
        length = 0;

        if (
            position >= text.Length
            || Decode(text: text, position: position, locale: locale, codePoint: out int codePoint) is not { } size
        )
        {
            return false;
        }

        length = size;

        if (codePoint < 0x80)
        {
            return range switch
            {
                Range.UPPER => codePoint is >= 'A' and <= 'Z',
                Range.LOWER => codePoint is >= 'a' and <= 'z',
                _ => codePoint is >= '0' and <= '9',
            };
        }

        return locale switch
        {
            SessionTextLocale.UTF8_ENGLISH => English(codePoint: codePoint, range: range),
            SessionTextLocale.ASCII => throw new PodmanRefusedException(
                "a character that is not ASCII is tested against a range in a locale whose ranges the tool lacks"
            ),
            _ => false,
        };
    }

    private static bool English(int codePoint, Range range)
    {
        if (range == Range.DIGIT)
        {
            return EnglishCharacterRanges.IsDigit(codePoint);
        }

        return EnglishCharacterRanges.IsLetter(codePoint)
            ? throw new PodmanRefusedException(
                "a letter that is not ASCII is tested against [A-Z] or [a-z], "
                    + "which split the English letters in a way the tool lacks"
            )
            : false;
    }

    // The length of the character at and its code point (a byte of 0x80 or more with LC_CTYPE C, any code point it
    // decodes in a UTF-8 locale), or null for a byte a UTF-8 locale refuses, which no bracket takes
    private static int? Decode(ReadOnlySpan<byte> text, int position, SessionTextLocale locale, out int codePoint)
    {
        if (locale == SessionTextLocale.BYTES || text[position] < 0x80)
        {
            codePoint = text[position];

            return 1;
        }

        int length = GlibcUtf8.Decode(text: text[position..], codePoint: out codePoint);

        return length == 0 ? null : length;
    }

    private enum Range
    {
        UPPER,
        LOWER,
        DIGIT,
    }
}
