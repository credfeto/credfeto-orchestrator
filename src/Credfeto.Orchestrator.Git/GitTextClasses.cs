using System;

namespace Credfeto.Orchestrator.Git;

// glibc's regex character classes in a GitTextLocale: each method takes the character the text starts with, as the
// regex splits it (one byte in BYTES, a GlibcUtf8 character otherwise, or one byte nothing matches), and says whether
// the bracket expression matches it and how many bytes it is
internal static class GitTextClasses
{
    // [A-Za-z]
    public static bool IsLetter(ReadOnlySpan<byte> text, GitTextLocale locale, out int length)
    {
        int codePoint = Character(text: text, locale: locale, length: out length, valid: out bool valid);

        if (!valid)
        {
            return false;
        }

        return locale == GitTextLocale.UTF8_ENGLISH
            ? EnglishCharacterRanges.IsLetter(codePoint)
            : codePoint < 0x80 && char.IsAsciiLetter((char)codePoint);
    }

    // [^0-9]
    public static bool IsNotDigit(ReadOnlySpan<byte> text, GitTextLocale locale)
    {
        int codePoint = Character(text: text, locale: locale, length: out _, valid: out bool valid);

        if (!valid)
        {
            return false;
        }

        return locale == GitTextLocale.UTF8_ENGLISH
            ? !EnglishCharacterRanges.IsDigit(codePoint)
            : codePoint is < '0' or > '9';
    }

    // [^:]* over the whole text: every character of it is one the bracket takes
    public static bool AreAllNotColon(ReadOnlySpan<byte> text, GitTextLocale locale)
    {
        return !text.Contains((byte)':') && (locale == GitTextLocale.BYTES || GlibcUtf8.IsValid(text));
    }

    private static int Character(ReadOnlySpan<byte> text, GitTextLocale locale, out int length, out bool valid)
    {
        if (locale == GitTextLocale.BYTES)
        {
            length = 1;
            valid = true;

            return text[0];
        }

        length = GlibcUtf8.Decode(text: text, codePoint: out int codePoint);
        valid = length > 0;

        if (!valid)
        {
            length = 1;
        }

        return codePoint;
    }
}
