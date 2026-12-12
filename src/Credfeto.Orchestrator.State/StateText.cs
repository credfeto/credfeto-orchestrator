using System;
using System.Text;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// The byte-level rules the lib/state reads follow
public static class StateText
{
    private const byte NEWLINE = (byte)'\n';
    private const byte FIRST_NON_ASCII = 0x80;
    private const byte TAB = (byte)'\t';
    private const byte CARRIAGE_RETURN = (byte)'\r';

    // $(cat file): the trailing newlines go
    public static ReadOnlySpan<byte> CommandSubstitution(ReadOnlySpan<byte> content)
    {
        int length = content.Length;

        while (length > 0 && content[length - 1] == NEWLINE)
        {
            length--;
        }

        return content[..length];
    }

    // $(cat file) as bash 5.3 takes it: every NUL byte dropped (bash warns "command substitution: ignored null byte in
    // input"), then the trailing newlines, so "3\n\0" and "3\0\n" are both "3". droppedNul says whether there was one.
    public static byte[] CommandSubstitutionDroppingNul(ReadOnlySpan<byte> content, out bool droppedNul)
    {
        return CommandSubstitution(DroppingNul(content: content, droppedNul: out droppedNul)).ToArray();
    }

    // The text with every NUL byte dropped, as bash's read drops them (silently) and its command substitution does
    // (with a warning); droppedNul says whether there was one
    public static byte[] DroppingNul(ReadOnlySpan<byte> content, out bool droppedNul)
    {
        droppedNul = content.Contains((byte)0);

        if (!droppedNul)
        {
            return content.ToArray();
        }

        byte[] kept = new byte[content.Length];
        int length = 0;

        foreach (byte value in content)
        {
            if (value != 0)
            {
                kept[length] = value;
                length++;
            }
        }

        return kept[..length];
    }

    // bash 5.3's legal_number, which [ a -ge b ] reads each side with (a side it rejects makes [ fail with "integer
    // expected", status 2): strtoimax in base 10, so any of the bytes \t \n \v \f \r and space first (isspace, the
    // same bytes in C, C.UTF-8 and en_US.UTF-8; no non-ASCII byte), an optional + or -, at least one ASCII digit and
    // nothing outside the 64-bit range however many leading zeros, then only those same bytes to the end
    public static bool TryLegalNumber(ReadOnlySpan<byte> text, out long value)
    {
        value = 0;
        int index = SkipSpaces(text: text, index: 0);
        bool negative = index < text.Length && text[index] == (byte)'-';

        if (index < text.Length && (negative || text[index] == (byte)'+'))
        {
            index++;
        }

        int digits = index;

        if (!TryMagnitude(text: text, negative: negative, index: ref index, magnitude: out ulong magnitude))
        {
            return false;
        }

        if (index == digits || SkipSpaces(text: text, index: index) != text.Length)
        {
            return false;
        }

        value = negative ? unchecked((long)(0UL - magnitude)) : (long)magnitude;

        return true;
    }

    public static bool TryLegalNumber(string text, out long value)
    {
        return TryLegalNumber(text: Encoding.UTF8.GetBytes(text), value: out value);
    }

    private static int SkipSpaces(ReadOnlySpan<byte> text, int index)
    {
        while (index < text.Length && (text[index] == (byte)' ' || text[index] is >= TAB and <= CARRIAGE_RETURN))
        {
            index++;
        }

        return index;
    }

    // The ASCII digits from index on, false past long's range (strtoimax's ERANGE)
    private static bool TryMagnitude(ReadOnlySpan<byte> text, bool negative, ref int index, out ulong magnitude)
    {
        ulong limit = negative ? (ulong)long.MaxValue + 1 : long.MaxValue;
        magnitude = 0;

        while (index < text.Length && text[index] is >= (byte)'0' and <= (byte)'9')
        {
            ulong digit = (ulong)(text[index] - '0');

            if (magnitude > (limit - digit) / 10)
            {
                return false;
            }

            magnitude = magnitude * 10 + digit;
            index++;
        }

        return true;
    }

    // bash drops a NUL byte from $(...) and read with a warning of its own, so the tool leaves such a file to bash
    public static void RefuseNul(ReadOnlySpan<byte> content, string path)
    {
        if (content.Contains((byte)0))
        {
            throw new StateRefusedException("NUL byte in " + path);
        }
    }

    // [[ =~ ^[0-9]+$ ]] and grep take a non-ASCII byte by the locale's rules, so the tool leaves such a file to bash
    public static void RefuseNonAscii(ReadOnlySpan<byte> content, string path)
    {
        RefuseNul(content: content, path: path);

        if (content.ContainsAnyInRange(lowInclusive: FIRST_NON_ASCII, highInclusive: byte.MaxValue))
        {
            throw new StateRefusedException("non-ASCII byte in " + path);
        }
    }

    // ^[0-9]+$ over the whole text
    public static bool IsDigits(ReadOnlySpan<byte> text)
    {
        return !text.IsEmpty && !text.ContainsAnyExceptInRange(lowInclusive: (byte)'0', highInclusive: (byte)'9');
    }

    public static bool IsDigits(ReadOnlySpan<char> text)
    {
        return !text.IsEmpty && !text.ContainsAnyExceptInRange(lowInclusive: '0', highInclusive: '9');
    }

    // [[ "${text}" =~ ^[0-9]+$ ]] in the caller's locale (StateTextLocales): with a UTF-8 LC_CTYPE glibc splits the
    // text into characters as GlibcUtf8 decodes them, a byte it refuses being a character no bracket takes; with
    // LC_CTYPE C each byte is one. Only an English collation takes a character other than the ASCII digits. A locale
    // the tool does not know (null) is answered only for ASCII text: a text holding a non-ASCII byte is refused.
    public static bool IsDigits(ReadOnlySpan<byte> text, GitTextLocale? locale, string path)
    {
        if (locale is null)
        {
            if (text.ContainsAnyInRange(lowInclusive: FIRST_NON_ASCII, highInclusive: byte.MaxValue))
            {
                throw new StateRefusedException("non-ASCII byte in " + path + " in a locale the tool does not know");
            }

            return IsDigits(text);
        }

        if (locale != GitTextLocale.UTF8_ENGLISH)
        {
            return IsDigits(text);
        }

        if (text.IsEmpty)
        {
            return false;
        }

        while (!text.IsEmpty)
        {
            int length = GlibcUtf8.Decode(text: text, codePoint: out int codePoint);

            if (length == 0 || !EnglishCharacterRanges.IsDigit(codePoint))
            {
                return false;
            }

            text = text[length..];
        }

        return true;
    }
}
