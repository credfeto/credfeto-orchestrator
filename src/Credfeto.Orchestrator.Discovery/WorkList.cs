using System;
using System.Collections.Generic;
using System.Globalization;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The work list for oneshot's item scan (#252): the priorities list after the --owner filter and how many items it
// holds, as the shell's jq -c '[.[] | select(.repository | startswith($owner + "/"))]' and jq 'length' give them. It
// prints the count on one line and, when there is an owner, the filtered list as compact JSON on the next
public static class WorkList
{
    private const char NEW_LINE = '\n';
    private const char REPLACEMENT_CHARACTER = '�';

    // Returns what to print, or null with the reason when the shell must filter and count the list itself: the list is
    // not one JSON array (jq iterates an object's values and counts a string's characters), an item to filter is not
    // an object or its repository is not a string (jq stops with an error there), the list holds U+FFFD,
    // which may stand for bytes that are not UTF-8, or reads as U+FFFD from an escape or a lone low surrogate, which
    // jq versions read differently
    public static string? Render(string items, string? owner, out string problem)
    {
        if (items.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem = "the list holds U+FFFD, which may stand for bytes that are not UTF-8";

            return null;
        }

        JqValue? list = Parse(items: items, problem: out problem);

        if (list is null)
        {
            return null;
        }

        if (JqFormatter.ToJson(list).Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem =
                "the list holds U+FFFD from an escape or a lone low surrogate, which jq versions read differently";

            return null;
        }

        if (string.IsNullOrEmpty(owner))
        {
            return Count(list.Items.Count) + NEW_LINE;
        }

        JqValue? filtered = Filter(list: list, prefix: owner + "/", problem: out problem);

        if (filtered is null)
        {
            return null;
        }

        return Count(filtered.Items.Count) + NEW_LINE + JqFormatter.ToJson(filtered) + NEW_LINE;
    }

    private static JqValue? Filter(JqValue list, string prefix, out string problem)
    {
        List<JqValue> kept = [];

        foreach (JqValue item in list.Items)
        {
            if (item.Kind != JqKind.DICTIONARY)
            {
                problem = "an item is " + item.TypeName() + ", whose repository jq cannot test";

                return null;
            }

            JqValue repository = JqOps.Field(value: item, name: "repository");

            if (repository.Kind != JqKind.TEXT)
            {
                problem = "an item's repository is " + repository.TypeName() + ", which startswith refuses";

                return null;
            }

            if (repository.Text.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal))
            {
                kept.Add(item);
            }
        }

        problem = string.Empty;

        return JqValue.FromArray([.. kept]);
    }

    private static JqValue? Parse(string items, out string problem)
    {
        try
        {
            JqValue list = JqParser.Parse(items);

            if (list.Kind != JqKind.ARRAY)
            {
                problem = "the list is " + list.TypeName() + ", not an array";

                return null;
            }

            problem = string.Empty;

            return list;
        }
        catch (JqException exception)
        {
            problem = "the list is not JSON: " + exception.Message;

            return null;
        }
    }

    private static string Count(int count)
    {
        return count.ToString(provider: CultureInfo.InvariantCulture);
    }
}
