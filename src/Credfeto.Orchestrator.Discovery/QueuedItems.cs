using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The queued items of one repository for dirty_branch_owned_by_queued_item (lib/github, #252): for each item of the
// priorities list whose repository is --repo, in order, what the shell's
// jq -r --arg repo "$repo" '.[] | select(.repository == $repo) | [.itemType, (.id | tostring),
// ((.isOnHold // false) | tostring)] | @tsv' prints, one line an item
public static class QueuedItems
{
    private const char NEW_LINE = '\n';
    private const char REPLACEMENT_CHARACTER = '�';

    // A whole number this long or shorter is printed by every jq version as its digits
    private const int MAX_ID_DIGITS = 15;

    // Returns what to print, or null with the reason when the shell must read the queue itself: the list is not one
    // JSON array (jq iterates an object's values), an item is not an object, or an item's repository, itemType, id or
    // isOnHold is not a plain value (anything but a string repository and itemType, a string or small whole-number
    // id, and a true, false, null or missing isOnHold), a string holds a character @tsv escapes or that jq versions
    // read differently (U+FFFD, a lone surrogate), or the list holds U+FFFD anywhere, which may stand for bytes that
    // are not UTF-8 or a lone surrogate. Every item is checked, not only the repository's, so a list jq would stop on is always left to jq
    public static string? Render(string items, string repository, out string problem)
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
            problem = "the list holds U+FFFD from an escape or a lone surrogate, which jq versions read differently";

            return null;
        }

        StringBuilder builder = new();

        foreach (JqValue item in list.Items)
        {
            string? line = Line(item: item, problem: out problem);

            if (line is null)
            {
                return null;
            }

            if (StringComparer.Ordinal.Equals(x: JqOps.Field(value: item, name: "repository").Text, y: repository))
            {
                builder.Append(line).Append(NEW_LINE);
            }
        }

        problem = string.Empty;

        return builder.ToString();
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

    // The item's line, checked as Render says, whichever repository it is in
    private static string? Line(JqValue item, out string problem)
    {
        if (item.Kind != JqKind.DICTIONARY)
        {
            problem = "an item is " + item.TypeName() + ", not an object";

            return null;
        }

        string? repository = PlainText(
            value: JqOps.Field(value: item, name: "repository"),
            name: "repository",
            problem: out problem
        );
        string? type = repository is null
            ? null
            : PlainText(value: JqOps.Field(value: item, name: "itemType"), name: "itemType", problem: out problem);
        string? id = type is null ? null : Id(value: JqOps.Field(value: item, name: "id"), problem: out problem);
        string? onHold = id is null
            ? null
            : OnHold(value: JqOps.Field(value: item, name: "isOnHold"), problem: out problem);

        return onHold is null ? null : string.Join(separator: '\t', type, id, onHold);
    }

    private static string? Id(JqValue value, out string problem)
    {
        if (value.Kind == JqKind.TEXT)
        {
            return PlainText(value: value, name: "id", problem: out problem);
        }

        if (
            value.Kind == JqKind.NUMBER
            && value.Text.Length is > 0 and <= MAX_ID_DIGITS
            && value.Text.All(char.IsAsciiDigit)
            && (value.Text.Length == 1 || value.Text[0] != '0')
        )
        {
            problem = string.Empty;

            return value.Text;
        }

        problem = "an item's id is " + value.TypeName() + " that is not a plain whole number";

        return null;
    }

    // (.isOnHold // false) | tostring
    private static string? OnHold(JqValue value, out string problem)
    {
        string? text = value.Kind switch
        {
            JqKind.TRUE => "true",
            JqKind.FALSE or JqKind.NULL => "false",
            _ => null,
        };

        problem = text is null ? "an item's isOnHold is " + value.TypeName() + ", not a boolean" : string.Empty;

        return text;
    }

    // A string @tsv prints as itself
    private static string? PlainText(JqValue value, string name, out string problem)
    {
        if (value.Kind != JqKind.TEXT)
        {
            problem = "an item's " + name + " is " + value.TypeName() + ", not a string";

            return null;
        }

        if (value.Text.Any(static character => character is '\t' or '\n' or '\r' or '\\' or '\0'))
        {
            problem = "an item's " + name + " holds a character @tsv escapes";

            return null;
        }

        return WorkItemFields.Text(value: value, name: "an item's " + name, problem: out problem);
    }
}
