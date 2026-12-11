using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The work list for oneshot's item scan (#252): the priorities list after the --owner filter and how many items it
// holds, as the shell's jq -c '[.[] | select(.repository | startswith($owner + "/"))]' and jq 'length' gave them. It
// prints the count on one line and, when there is an owner, the filtered list as compact JSON on the next
public static class WorkList
{
    private const char NEW_LINE = '\n';

    // Returns what to print, or null with the reason where the shell's filter or count failed, so the main loop ends
    // the tick: the list is not one JSON text, jq cannot iterate it or test an item's repository (an item that is not
    // an object, or a repository that is not a string), or its length is not a whole number. jq reads the list
    // (JqTextInput), so it may hold U+FFFD; an object list is iterated by its values and counted by its keys, a string
    // counted by its characters and null counts as none
    public static string? Render(string items, string? owner, out string problem)
    {
        JqValue? list = JqTextInput.Single(text: items, problem: out problem);

        if (list is null)
        {
            return null;
        }

        try
        {
            if (string.IsNullOrEmpty(owner))
            {
                return Count(list: list, problem: out problem);
            }

            JqValue filtered = Filter(list: list, prefix: owner + "/");
            string? count = Count(list: filtered, problem: out problem);

            return count is null ? null : count + JqFormatter.ToJson(filtered) + NEW_LINE;
        }
        catch (JqException exception)
        {
            problem = "jq fails on the list: " + exception.Message;

            return null;
        }
    }

    // [.[] | select(.repository | startswith($prefix))]
    private static JqValue Filter(JqValue list, string prefix)
    {
        List<JqValue> kept = [];

        foreach (JqValue item in JqOps.Iterate(list))
        {
            JqValue repository = JqOps.Field(value: item, name: "repository");

            if (repository.Kind != JqKind.TEXT)
            {
                throw new JqException("startswith() requires string inputs, not " + repository.TypeName());
            }

            if (repository.Text.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal))
            {
                kept.Add(item);
            }
        }

        return JqValue.FromArray([.. kept]);
    }

    // jq 'length' and its line, when the count is a whole number as the shell's [[ =~ ^[0-9]+$ ]] wants it
    private static string? Count(JqValue list, out string problem)
    {
        string count = JqFormatter.ToJson(JqOps.Length(list));

        if (count.Length == 0 || !count.All(char.IsAsciiDigit))
        {
            problem = "the list's length is " + count + ", not a whole number";

            return null;
        }

        problem = string.Empty;

        return count + NEW_LINE;
    }
}
