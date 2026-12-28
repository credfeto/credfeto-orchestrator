using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The work queue's answer as lib/github's _work_queue_parse read it (slice 128 of 128 of #252): the list's JSON, its
// count, the ORCHESTRATOR_SKIP_REPOS entries that are not owner/name, each item's id, itemType, repository and priority
// (four fields an item) and each item's gate
[DebuggerDisplay("Count={Count}")]
public sealed record TickWorkList(
    string ListJson,
    int Count,
    IReadOnlyList<string> Ignored,
    IReadOnlyList<string> ItemFields,
    IReadOnlyList<string> Gates
)
{
    private const int HEAD = 4;

    private const int FIELDS_PER_ITEM = 4;

    private static readonly string[] KnownGates = ["ok", "bad-id", "bad-type", "bad-repo", "skip-setting"];

    // An "ok" answer whose counts are digits, whose list holds no ignored entries unless it holds items, whose field
    // count matches the counts and whose gates are each one the loop knows; else null
    public static TickWorkList? Read(IReadOnlyList<byte[]> answer)
    {
        string[] fields = [.. answer.Select(static field => Encoding.UTF8.GetString(field))];

        if (fields.Length < HEAD || !StringComparer.Ordinal.Equals(x: fields[0], y: "ok"))
        {
            return null;
        }

        int? count = Digits(fields[1]);
        int? ignored = Digits(fields[3]);

        if (count is null || ignored is null || count.Value == 0 && ignored.Value != 0)
        {
            return null;
        }

        int items = count.Value * FIELDS_PER_ITEM;

        if (fields.Length != HEAD + ignored.Value + count.Value * (FIELDS_PER_ITEM + 1))
        {
            return null;
        }

        string[] gates = fields[(HEAD + ignored.Value + items)..];

        return gates.All(static gate => KnownGates.Contains(value: gate, comparer: StringComparer.Ordinal))
            ? new(
                ListJson: fields[2],
                Count: count.Value,
                Ignored: fields[HEAD..(HEAD + ignored.Value)],
                ItemFields: fields[(HEAD + ignored.Value)..(HEAD + ignored.Value + items)],
                Gates: gates
            )
            : null;
    }

    private static int? Digits(string text)
    {
        return
            text.Length is > 0 and < 10
            && text.All(static character => character is >= '0' and <= '9')
            && int.TryParse(
                s: text,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int n
            )
            ? n
            : null;
    }
}
