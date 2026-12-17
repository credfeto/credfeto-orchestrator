using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// main's work list in one read (slice 101 of ~110, #252): the priorities feed as discovery priorities fetched it, then
// what read_work_list, read_work_item_fields and read_item_gates made of it, each read as the shell read the one before
// it. It prints, each ended by a NUL: "ok", how many items the owner's list holds, that list as compact JSON (the feed
// itself without an owner), how many ORCHESTRATOR_SKIP_REPOS entries are not owner/name, those entries, and then, when
// the list holds any items, every item's four fields and every item's gate. An empty list stops after the ignored-entry
// count, which is then 0, as main ended the tick before it read any item's fields or gates
public static class WorkQueueAnswer
{
    public const string OK = "ok";
    public const string UNREACHABLE = "unreachable";
    public const string UNPARSEABLE = "unparseable";

    private const char NUL = '\0';
    private const char NEW_LINE = '\n';
    private const int FIELDS_PER_ITEM = 4;

    // What the shell's printf '%s' wrote to each read's stdin: the read before it printed the text as UTF-8, a lone
    // surrogate as U+FFFD, and the command substitution dropped its trailing newlines
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private static readonly string[] Gates =
    [
        ItemGates.OK,
        ItemGates.BAD_ID,
        ItemGates.BAD_TYPE,
        ItemGates.BAD_REPO,
        ItemGates.SKIP_SETTING,
    ];

    // The answer for a feed that could not be read after every attempt, or that answered with something other than the
    // expected JSON: the word and the URL that was asked, for the shell's warning
    public static string Failed(string status, string feed)
    {
        return status + NUL + feed + NUL;
    }

    // Returns what to print for the feed's filtered items (null where the feed's body held no JSON value, which the
    // shell held as an empty list), or null with the reason wherever main ended the tick: the list cannot be filtered
    // and counted, its items' fields cannot be read, or their gates cannot be checked
    public static string? Render(string? items, string? owner, string skipRepos, out string problem)
    {
        string feed = AsShellRead(items ?? string.Empty);
        string? list = OwnersList(items: feed, owner: owner, count: out int count, problem: out problem);

        if (list is null)
        {
            return null;
        }

        StringBuilder builder = new();
        builder.Append(OK).Append(NUL).Append(count.ToString(CultureInfo.InvariantCulture)).Append(NUL);
        builder.Append(list).Append(NUL);

        if (count == 0)
        {
            builder.Append('0').Append(NUL);

            return builder.ToString();
        }

        string input = AsShellRead(list);
        IReadOnlyList<string>? fields = ItemFields(items: input, count: count, problem: out problem);

        if (fields is null)
        {
            return null;
        }

        IReadOnlyList<string>? gates = ItemGateAnswer(
            items: input,
            skipRepos: skipRepos,
            count: count,
            problem: out problem
        );

        if (gates is null)
        {
            return null;
        }

        // item-gates answers with the ignored-entry count and entries first; the fields go between them and the gates
        int gatesStart = gates.Count - count;

        foreach (string entry in gates.Take(gatesStart))
        {
            builder.Append(entry).Append(NUL);
        }

        foreach (string value in fields.Concat(gates.Skip(gatesStart)))
        {
            builder.Append(value).Append(NUL);
        }

        problem = string.Empty;

        return builder.ToString();
    }

    // read_work_list: the count, and the owner's list (the list itself without an owner), or null where it warned that
    // it could not filter and count the list
    private static string? OwnersList(string items, string? owner, out int count, out string problem)
    {
        count = 0;
        string? printed = WorkList.Render(items: items, owner: owner, problem: out problem);

        if (printed is null)
        {
            problem = "cannot filter and count the work list: " + problem;

            return null;
        }

        string answer = printed.TrimEnd(NEW_LINE);
        int lineEnd = answer.IndexOf(NEW_LINE, StringComparison.Ordinal);
        string countText = lineEnd < 0 ? answer : answer[..lineEnd];
        string list = items;

        if (!string.IsNullOrEmpty(owner))
        {
            list = lineEnd < 0 ? string.Empty : answer[(lineEnd + 1)..];

            if (list.Length == 0 || list.Contains(NEW_LINE, StringComparison.Ordinal))
            {
                countText = string.Empty;
            }
        }
        else if (lineEnd >= 0)
        {
            countText = string.Empty;
        }

        if (
            countText.Length == 0
            || !countText.All(char.IsAsciiDigit)
            || !int.TryParse(
                s: countText,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out count
            )
        )
        {
            problem = "cannot filter and count the work list: its count is not a whole number";

            return null;
        }

        return list;
    }

    // read_work_item_fields: four fields an item, or null where the read failed or gave another number of fields
    private static IReadOnlyList<string>? ItemFields(string items, int count, out string problem)
    {
        string? printed = WorkItemFields.Render(items: items, problem: out problem);

        if (printed is null)
        {
            problem = "cannot read the work items: " + problem;

            return null;
        }

        IReadOnlyList<string> fields = MapFile(printed);

        if (fields.Count != (long)count * FIELDS_PER_ITEM)
        {
            problem = string.Create(
                provider: CultureInfo.InvariantCulture,
                $"cannot read the work items: {fields.Count} field(s) for {count} item(s)"
            );

            return null;
        }

        problem = string.Empty;

        return fields;
    }

    // read_item_gates: the ignored-entry count, the ignored entries and one gate an item, or null where the read failed
    // or gave an answer the shell could not read
    private static IReadOnlyList<string>? ItemGateAnswer(string items, string skipRepos, int count, out string problem)
    {
        string? printed = ItemGates.Render(items: items, skipRepos: skipRepos, problem: out problem);

        if (printed is null)
        {
            problem = "cannot check the work items: " + problem;

            return null;
        }

        IReadOnlyList<string> answer = MapFile(printed);
        string ignoredText = answer.Count > 0 ? answer[0] : string.Empty;

        if (
            ignoredText.Length > 0
            && ignoredText.All(char.IsAsciiDigit)
            && int.TryParse(
                s: ignoredText,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int ignored
            )
            && answer.Count == 1L + ignored + count
            && answer.Skip(1 + ignored).All(gate => Gates.Contains(value: gate, comparer: StringComparer.Ordinal))
        )
        {
            problem = string.Empty;

            return answer;
        }

        problem = "cannot check the work items: an answer the shell cannot read";

        return null;
    }

    // mapfile -d '' -t: the text split at its NULs, a last field without one kept when it is not empty
    private static IReadOnlyList<string> MapFile(string text)
    {
        List<string> fields = [.. text.Split(NUL)];

        if (fields.Count > 0 && fields[^1].Length == 0)
        {
            fields.RemoveAt(fields.Count - 1);
        }

        return fields;
    }

    // The text as the next read got it on stdin: printed as UTF-8, its trailing newlines dropped, read back as jq reads
    private static string AsShellRead(string text)
    {
        return JqUtf8.Decode(Utf8.GetBytes(text.TrimEnd(NEW_LINE)));
    }
}
