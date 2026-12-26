using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// How the board reads take the tool's answers apart for RestBoardListing and RestBoardCard (slice 124 of ~128 of
// #252): lines as bash's reads give them
internal static class RestBoardText
{
    // Each line without its newline; text after the last newline a line too
    public static IReadOnlyList<byte[]> Lines(byte[] text)
    {
        List<byte[]> lines = [];
        int start = 0;
        int newline;

        while ((newline = Array.IndexOf(array: text, value: (byte)'\n', startIndex: start)) >= 0)
        {
            lines.Add(text[start..newline]);
            start = newline + 1;
        }

        if (start < text.Length)
        {
            lines.Add(text[start..]);
        }

        return lines;
    }

    // IFS= read -r of the line at: empty at end of file
    public static byte[] LineAt(IReadOnlyList<byte[]> lines, int at)
    {
        return at < lines.Count ? lines[at] : [];
    }

    public static bool IsEither(ReadOnlySpan<byte> line, ReadOnlySpan<byte> one, ReadOnlySpan<byte> other)
    {
        return line.SequenceEqual(one) || line.SequenceEqual(other);
    }
}
