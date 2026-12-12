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
        List<byte> stored = [];
        bool sawEscape = false;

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
                value = Bound(stored: stored, sawEscape: sawEscape);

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

        value = Bound(stored: stored, sawEscape: sawEscape);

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

    // The text bound to the variable: up to the first stored NUL byte, then dequote_string when an escape was seen
    private static byte[] Bound(List<byte> stored, bool sawEscape)
    {
        int end = stored.IndexOf(0);
        byte[] text = [.. end < 0 ? stored : stored.GetRange(index: 0, count: end)];

        if (!sawEscape || text.Length == 0)
        {
            return text;
        }

        List<byte> unquoted = [];
        int index = 0;

        while (index < text.Length)
        {
            // A CTLESC quotes the byte after it; a last one with nothing after it stays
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
