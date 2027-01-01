using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// The tool's github board-items and board-item-status answers taken apart for the pull request rest path, the Issue
// path and the Blocked notice (slice 135 of 140 of #252), as the tick's own board reads take them: a card per line as
// its kind, owner/repo/number key and Status name; a card's presence and Status name. The answer is read with or
// without the newline that ends it, so a $(...) that dropped it reads the same
internal static class BoardToolAnswers
{
    // Each card the board-items answer lists as its key and Status name, or null when the answer cannot be read
    public static IReadOnlyList<(byte[] Kind, byte[] Key, byte[] Status)>? Items(ReadOnlySpan<byte> answer)
    {
        List<(byte[] Kind, byte[] Key, byte[] Status)> items = [];

        foreach (byte[] line in Lines(answer))
        {
            (byte[] Kind, byte[] Key, byte[] Status)? item = Item(line);

            if (item is null)
            {
                return null;
            }

            items.Add(item.Value);
        }

        return items;
    }

    // The card's presence (true when the item has one) and its Status name, empty for none; null when the answer
    // cannot be read
    public static (bool Present, byte[] Status)? Card(ReadOnlySpan<byte> answer)
    {
        ReadOnlySpan<byte> text = answer.EndsWith("\n"u8) ? answer[..^1] : answer;

        if (text.SequenceEqual("absent"u8))
        {
            return (false, []);
        }

        if (!text.StartsWith("present\t"u8))
        {
            return null;
        }

        ReadOnlySpan<byte> status = text["present\t".Length..];

        return status.IndexOfAny((byte)'\t', (byte)'\n') >= 0 ? null : (true, status.ToArray());
    }

    // The id of the option with that name, the last one to have it as the shell's assignments leave it; null for none
    public static byte[]? OptionId(IReadOnlyList<(byte[] Name, byte[] Id)> options, ReadOnlySpan<byte> name)
    {
        byte[]? found = null;

        foreach ((byte[] optionName, byte[] id) in options)
        {
            if (optionName.AsSpan().SequenceEqual(name))
            {
                found = id;
            }
        }

        return found;
    }

    // Kind, key and Status: three tab-separated fields, the kind Issue or PullRequest, none empty
    private static (byte[] Kind, byte[] Key, byte[] Status)? Item(byte[] line)
    {
        int first = Array.IndexOf(array: line, value: (byte)'\t');

        if (first < 1)
        {
            return null;
        }

        int second = Array.IndexOf(array: line, value: (byte)'\t', startIndex: first + 1);

        bool shaped =
            second > first + 1
            && second < line.Length - 1
            && Array.IndexOf(array: line, value: (byte)'\t', startIndex: second + 1) < 0;

        if (!shaped)
        {
            return null;
        }

        byte[] kind = line[..first];
        bool known = kind.AsSpan().SequenceEqual("Issue"u8) || kind.AsSpan().SequenceEqual("PullRequest"u8);

        return known ? (kind, line[(first + 1)..second], line[(second + 1)..]) : null;
    }

    // The lines of the answer without their newlines; an empty answer has none
    private static List<byte[]> Lines(ReadOnlySpan<byte> answer)
    {
        List<byte[]> lines = [];
        ReadOnlySpan<byte> rest = answer;

        while (rest.Length > 0)
        {
            int newline = rest.IndexOf((byte)'\n');

            if (newline < 0)
            {
                lines.Add(rest.ToArray());

                break;
            }

            lines.Add(rest[..newline].ToArray());
            rest = rest[(newline + 1)..];
        }

        return lines;
    }
}
