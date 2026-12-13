using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.State;

// grep -E '^[0-9]+$' <file>, as GNU grep 3.12 prints it on the prod hosts, in every locale: [0-9] takes the ASCII
// digits alone in C, POSIX, C.UTF-8, en_US.UTF-8, en_GB.UTF-8 and mixed LC_CTYPE / LC_COLLATE pairs (probed over every
// code point and byte), so a line with any other byte never matches, and a line it prints never holds an encoding
// error. grep reads the file Chunk bytes at a time and handles each line in the read that brings its newline (the last
// line, with no newline, at the end of the file). It looks for a NUL byte in each read; from the read that brings the
// first one on, the file is binary and grep prints no more lines ("binary file matches" goes to stderr). A file longer
// than its first read with a hole after that read (lseek SEEK_HOLE) is binary from the start. A read that fails ends
// the file with an error, the unfinished last line not handled.
public static class StateGrep
{
    public const int Chunk = 98304;

    private const byte NEWLINE = (byte)'\n';

    // The lines grep prints, without their newlines, in file order
    public static List<byte[]> DigitLines(ReadOnlySpan<byte> content, bool failed, bool hole)
    {
        List<byte[]> lines = [];

        if (hole)
        {
            return lines;
        }

        int nul = content.IndexOf((byte)0);

        // A line is handled when its newline lies before the first byte of the read that holds the first NUL
        int cut = nul < 0 ? content.Length : nul / Chunk * Chunk;
        int start = 0;

        while (start < content.Length)
        {
            int length = content[start..].IndexOf(NEWLINE);

            if (length < 0)
            {
                // The last line, at the end of a file that ended without a NUL byte or an error
                length = nul < 0 && !failed ? content.Length - start : -1;
            }
            else if (start + length >= cut)
            {
                length = -1;
            }

            if (length < 0)
            {
                break;
            }

            ReadOnlySpan<byte> line = content.Slice(start: start, length: length);

            if (StateText.IsDigits(line))
            {
                lines.Add(line.ToArray());
            }

            start += length + 1;
        }

        return lines;
    }

    // Whether grep says "binary file matches": once the file is binary (from the read that holds the first NUL byte,
    // or from the start for a file with a hole), it goes on through the lines it did not print, with each NUL byte
    // ending a line as a newline does, and says so at the first that matches (the last line counted at the end of the
    // file, but not after a read error)
    public static bool BinaryMatches(ReadOnlySpan<byte> content, bool failed, bool hole)
    {
        int nul = content.IndexOf((byte)0);

        if (!hole && nul < 0)
        {
            return false;
        }

        int start = hole ? 0 : Unprinted(content: content, cut: nul / Chunk * Chunk);

        while (start < content.Length)
        {
            int length = content[start..].IndexOfAny(NEWLINE, (byte)0);

            if (length < 0)
            {
                return !failed && StateText.IsDigits(content[start..]);
            }

            if (StateText.IsDigits(content.Slice(start: start, length: length)))
            {
                return true;
            }

            start += length + 1;
        }

        return false;
    }

    // Where the first line grep did not print starts: the line whose newline is at or after cut
    private static int Unprinted(ReadOnlySpan<byte> content, int cut)
    {
        int start = 0;

        while (start < content.Length)
        {
            int length = content[start..].IndexOf(NEWLINE);

            if (length < 0 || start + length >= cut)
            {
                return start;
            }

            start += length + 1;
        }

        return start;
    }
}
