using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.State;

// bash 5.3's IFS= read -r of one line from a file (probed against bash 5.3.20 and glibc 2.44, and read.def): byte for
// byte in every locale, apart from how a NUL byte goes. The read loop drops a NUL byte silently and stores CTLESC
// (0x01) and CTLNUL (0x7f) behind a CTLESC, which the variable's binding removes again (dequote_string). With a UTF-8
// LC_CTYPE a byte with the high bit set that glibc's mbrtowc takes as the start of a character (C2 to FD) makes
// read_mbchar read the rest of it one byte at a time, as long as each is a continuation byte (80 to BF) and the
// character is not complete; it stores each byte it reads as it is, the first one that is not a continuation byte too
// (a newline excepted: that is pushed back and ends the line). A NUL byte stored that way ends the variable's text (a
// C string), and a 0x01 stored that way is taken as a CTLESC by dequote_string when the line also had an escaped one
// (dequote_string keeps a last CTLESC with nothing after it).
public static class StateRead
{
    private const byte CTLESC = 0x01;
    private const byte CTLNUL = 0x7F;
    private const byte NEWLINE = (byte)'\n';

    // The next line from position: true with the variable's bytes when a newline ended it (read's status 0), false
    // at the end of the file before one (status 1). position moves past the newline.
    public static bool TryReadLine(ReadOnlySpan<byte> content, ref int position, bool utf8, out byte[] value)
    {
        bool ended = ReadStored(
            content: content,
            position: ref position,
            utf8: utf8,
            stored: out List<byte> stored,
            sawEscape: out bool sawEscape
        );
        value = Bound(text: CString(stored), sawEscape: sawEscape);

        return ended;
    }

    // read -r of the first line with the default IFS (space, tab and newline) into one variable: as TryReadLine, but
    // the blanks (spaces and tabs) at either end are dropped. bash takes the first word as the variable's text when
    // only blanks follow it, else it drops the blanks at the end of the line, together with a quoted 0x01 or 0x7f
    // right before one when the line had an escape (strip_trailing_ifs_whitespace); a raw 0x01 that read_mbchar stored
    // quotes the byte after it, so a blank there does not end the word.
    public static byte[] ReadFirstLineSplit(ReadOnlySpan<byte> content, bool utf8)
    {
        return ReadFirstLineFields(content: content, utf8: utf8, count: 1)[0];
    }

    // read -r of the first line with the default IFS into count variables (read -r a b c for three): the blanks at
    // the start go, each variable but the last takes the next word (get_word_from_string: up to a blank, a CTLESC
    // quoting the byte after it, then the blanks after it skipped), or nothing once the line is used up, and the last
    // takes the rest of the line as ReadFirstLineSplit's one variable does. Each is dequoted when the line had an
    // escape.
    public static IReadOnlyList<byte[]> ReadFirstLineFields(ReadOnlySpan<byte> content, bool utf8, int count)
    {
        int position = 0;
        ReadStored(
            content: content,
            position: ref position,
            utf8: utf8,
            stored: out List<byte> stored,
            sawEscape: out bool sawEscape
        );
        byte[] line = CString(stored);
        int start = SkipBlanks(text: line, index: 0);
        byte[][] fields = new byte[count][];

        for (int field = 0; field < count - 1; field++)
        {
            ReadOnlySpan<byte> word = line.AsSpan(start);
            int wordEnd = WordEnd(word);
            fields[field] = Bound(text: word[..wordEnd].ToArray(), sawEscape: sawEscape);
            start = SkipBlanks(text: line, index: start + wordEnd);
        }

        fields[count - 1] = LastField(rest: line.AsSpan(start), sawEscape: sawEscape);

        return fields;
    }

    // The last variable: the word alone when only blanks follow it, else the rest of the line less its trailing blanks
    private static byte[] LastField(ReadOnlySpan<byte> rest, bool sawEscape)
    {
        int wordEnd = WordEnd(rest);
        int next = SkipBlanks(text: rest, index: wordEnd);
        byte[] text =
            next >= rest.Length ? rest[..wordEnd].ToArray() : StripTrailingBlanks(text: rest, sawEscape: sawEscape);

        return Bound(text: text, sawEscape: sawEscape);
    }

    private static int SkipBlanks(ReadOnlySpan<byte> text, int index)
    {
        while (index < text.Length && IsBlank(text[index]))
        {
            index++;
        }

        return index;
    }

    private static bool IsBlank(byte value)
    {
        return value is (byte)' ' or (byte)'\t';
    }

    // string_extract_verbatim with the default IFS: up to the first blank, a CTLESC quoting the byte after it
    private static int WordEnd(ReadOnlySpan<byte> text)
    {
        int index = 0;

        while (index < text.Length)
        {
            if (text[index] == CTLESC)
            {
                index += 2;

                continue;
            }

            if (IsBlank(text[index]))
            {
                return index;
            }

            index++;
        }

        return text.Length;
    }

    // strip_trailing_ifs_whitespace: blanks at the end (never the first byte), and with an escape seen a CTLESC
    // followed by a blank
    private static byte[] StripTrailingBlanks(ReadOnlySpan<byte> text, bool sawEscape)
    {
        int last = text.Length - 1;

        while (last > 0 && (IsBlank(text[last]) || sawEscape && IsEscapedBlank(text: text, index: last)))
        {
            last--;
        }

        return text[..(last + 1)].ToArray();
    }

    private static bool IsEscapedBlank(ReadOnlySpan<byte> text, int index)
    {
        return text[index] == CTLESC && index + 1 < text.Length && IsBlank(text[index + 1]);
    }

    // The read loop: the bytes stored for the line (escapes included) and whether an escape was added; true when a
    // newline ended the line
    private static bool ReadStored(
        ReadOnlySpan<byte> content,
        ref int position,
        bool utf8,
        out List<byte> stored,
        out bool sawEscape
    )
    {
        stored = [];
        sawEscape = false;

        while (position < content.Length)
        {
            byte next = content[position];
            position++;

            if (next == 0)
            {
                continue;
            }

            if (next == NEWLINE)
            {
                return true;
            }

            if (next is CTLESC or CTLNUL)
            {
                stored.Add(CTLESC);
                sawEscape = true;
            }

            stored.Add(next);

            if (utf8)
            {
                position = ReadRestOfCharacter(content: content, position: position, lead: next, stored: stored);
            }
        }

        return false;
    }

    // read_mbchar: the continuation bytes after a lead byte, stored as read, and the first byte that is not one
    private static int ReadRestOfCharacter(ReadOnlySpan<byte> content, int position, byte lead, List<byte> stored)
    {
        int needed = ContinuationBytes(lead);

        while (needed > 0 && position < content.Length && content[position] != NEWLINE)
        {
            byte next = content[position];
            position++;
            stored.Add(next);

            if (next is < 0x80 or > 0xBF)
            {
                break;
            }

            needed--;
        }

        return position;
    }

    // How many continuation bytes glibc's mbrtowc waits for after a lead byte (it returns -2 until then); 0 for a byte
    // it refuses at once (ASCII never comes here as a lead)
    private static int ContinuationBytes(byte lead)
    {
        return lead switch
        {
            >= 0xC2 and <= 0xDF => 1,
            >= 0xE0 and <= 0xEF => 2,
            >= 0xF0 and <= 0xF7 => 3,
            >= 0xF8 and <= 0xFB => 4,
            0xFC or 0xFD => 5,
            _ => 0,
        };
    }

    // The stored bytes as the C string bash goes on with: up to the first NUL byte
    private static byte[] CString(List<byte> stored)
    {
        int end = stored.IndexOf(0);

        return [.. end < 0 ? stored : stored.GetRange(index: 0, count: end)];
    }

    // The text bound to the variable: dequote_string when an escape was seen (a CTLESC quotes the byte after it; a
    // last one with nothing after it stays)
    private static byte[] Bound(byte[] text, bool sawEscape)
    {
        if (!sawEscape || text.Length == 0)
        {
            return text;
        }

        List<byte> unquoted = [];
        int index = 0;

        while (index < text.Length)
        {
            if (text[index] == CTLESC && index + 1 < text.Length)
            {
                index++;
            }

            unquoted.Add(text[index]);
            index++;
        }

        return [.. unquoted];
    }
}
