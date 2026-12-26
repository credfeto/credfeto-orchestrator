using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// _WF_OPTION_IDS as the child sent it for the rest of the pull-request path (slice 124 of ~128 of #252,
// PullRequestRestRequest), read as PullRequestBlockedNotice reads its own: name and id pairs, each joined by a unit
// separator and ended by a record separator, as many as the count says
internal static class RestOptions
{
    private const byte UNIT_SEPARATOR = 0x1f;

    private const byte RECORD_SEPARATOR = 0x1e;

    private const int MAX_COUNT_DIGITS = 3;

    // The pairs in bash's iteration order, or null when they do not match the count
    public static IReadOnlyList<(byte[] Name, byte[] Id)>? Parse(ReadOnlySpan<byte> count, ReadOnlySpan<byte> options)
    {
        int? expected = Count(count);
        ReadOnlySpan<byte> rest = options;
        List<(byte[] Name, byte[] Id)> pairs = [];

        while (expected is not null && !rest.IsEmpty)
        {
            int end = rest.IndexOf(RECORD_SEPARATOR);

            if (end < 0)
            {
                return null;
            }

            ReadOnlySpan<byte> record = rest[..end];
            int unit = record.IndexOf(UNIT_SEPARATOR);

            if (unit <= 0 || record[(unit + 1)..].Contains(UNIT_SEPARATOR))
            {
                return null;
            }

            pairs.Add((record[..unit].ToArray(), record[(unit + 1)..].ToArray()));
            rest = rest[(end + 1)..];
        }

        return expected == pairs.Count ? pairs : null;
    }

    // 0, or 1 to 3 ASCII digits without a leading 0, as bash's ${#...[@]} prints a count; else null
    private static int? Count(ReadOnlySpan<byte> text)
    {
        if (text.IsEmpty || text.Length > MAX_COUNT_DIGITS || text.Length > 1 && text[0] == (byte)'0')
        {
            return null;
        }

        int value = 0;

        foreach (byte digit in text)
        {
            if (digit is < (byte)'0' or > (byte)'9')
            {
                return null;
            }

            value = value * 10 + (digit - '0');
        }

        return value;
    }
}
