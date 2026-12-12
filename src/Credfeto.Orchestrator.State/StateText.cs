using System;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// The byte-level rules the lib/state reads follow
public static class StateText
{
    private const byte NEWLINE = (byte)'\n';
    private const byte FIRST_NON_ASCII = 0x80;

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
        droppedNul = content.Contains((byte)0);

        if (!droppedNul)
        {
            return CommandSubstitution(content).ToArray();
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

        return CommandSubstitution(kept.AsSpan(start: 0, length: length)).ToArray();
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
