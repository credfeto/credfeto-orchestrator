using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// bash 5.3's [[ a < b ]], which is strcoll (a, b) < 0 in the caller's LC_COLLATE, for the strings the digest compares
// (a marker date [[ =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}$ ]] took, and date's ASCII output). C, POSIX and C.UTF-8 compare
// the bytes (glibc's C.UTF-8 has no collation rules, so strcoll is strcmp); en_US.UTF-8 and en_GB.UTF-8 compare
// glibc's strxfrm keys (EnglishDigitCollation), which only the digits [0-9] takes there and the hyphen have.
public static class StateCollation
{
    private const byte LEVEL_SEPARATOR = 0x01;
    private const int LEVELS = 4;

    private static readonly FrozenDictionary<int, Weights> English = ParseTable();

    // strcoll (left, right) as a sign
    public static int Compare(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, bool english)
    {
        int compared = english
            ? SortKey(left).AsSpan().SequenceCompareTo(SortKey(right))
            : left.SequenceCompareTo(right);

        return Math.Sign(compared);
    }

    // strxfrm in en_US.UTF-8 of a string of the characters the table holds; anything else is refused
    public static byte[] SortKey(ReadOnlySpan<byte> text)
    {
        List<Weights> characters = [];

        while (!text.IsEmpty)
        {
            int length = GlibcUtf8.Decode(text: text, codePoint: out int codePoint);

            if (length == 0 || !English.TryGetValue(key: codePoint, value: out Weights? weights))
            {
                throw new StateRefusedException("a character the tool has no en_US collation weights for");
            }

            characters.Add(weights);
            text = text[length..];
        }

        List<byte> key = [];

        for (int level = 0; level < LEVELS; level++)
        {
            if (level > 0)
            {
                key.Add(LEVEL_SEPARATOR);
            }

            foreach (Weights weights in characters)
            {
                key.AddRange(weights.Level(level));
            }
        }

        return [.. key];
    }

    private static FrozenDictionary<int, Weights> ParseTable()
    {
        Dictionary<int, Weights> table = [];

        foreach (string line in EnglishDigitCollation.TABLE.Split('\n'))
        {
            string[] fields = line.Split(' ');
            int secondLevel = int.Parse(s: fields[2], provider: CultureInfo.InvariantCulture);
            byte[] second = new byte[secondLevel];
            Array.Fill(array: second, value: (byte)2);
            table[int.Parse(s: fields[0], style: NumberStyles.HexNumber, provider: CultureInfo.InvariantCulture)] = new(
                First: Bytes(fields[1]),
                Second: second,
                Third: Bytes(fields[3]),
                Fourth: [LEVEL_SEPARATOR, .. Convert.FromHexString(fields[4])]
            );
        }

        return table.ToFrozenDictionary();
    }

    private static byte[] Bytes(string hex)
    {
        return StringComparer.Ordinal.Equals(x: hex, y: "-") ? [] : Convert.FromHexString(hex);
    }

    [DebuggerDisplay("First={First.Length}")]
    private sealed record Weights(byte[] First, byte[] Second, byte[] Third, byte[] Fourth)
    {
        public byte[] Level(int level)
        {
            return level switch
            {
                0 => this.First,
                1 => this.Second,
                2 => this.Third,
                _ => this.Fourth,
            };
        }
    }
}
