using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The work list's fields for oneshot's item scan (#252): for each item of the priorities list, in order, what the
// shell's $(jq -r '.id'), $(jq -r '.itemType'), $(jq -r '.repository') and $(jq -r '.priority') give it, each ended by a
// NUL. jq -r prints a string as itself and anything else as indented JSON, and the command substitution drops the
// trailing newlines
public static class WorkItemFields
{
    private const char NUL = '\0';
    private const char NEW_LINE = '\n';

    private static readonly string[] Names = ["id", "itemType", "repository", "priority"];

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    // Returns the fields, or null with the reason as Read gives it
    public static string? Render(string items, out string problem)
    {
        IReadOnlyList<string>? fields = Read(items: items, problem: out problem);

        if (fields is null)
        {
            return null;
        }

        StringBuilder builder = new();

        foreach (string field in fields)
        {
            builder.Append(field).Append(NUL);
        }

        return builder.ToString();
    }

    // The fields as a list, four an item (discovery item-gates reads them too), or null with the reason when the list is
    // not one JSON text (the shell's count of it failed, so the loop never read its items) or is a number (whose length
    // the loop would have counted up to). jq reads the list (JqTextInput), so it may hold U+FFFD. An item jq cannot
    // index (neither an object nor null) gives four empty fields, as jq -r fails on it and prints nothing; so does
    // every item of a list that is not an array (jq cannot index an object or a string with a number), as many as its
    // length, the shell's count of it
    public static IReadOnlyList<string>? Read(string items, out string problem)
    {
        JqValue? list = JqTextInput.Single(text: items, problem: out problem);

        if (list is null)
        {
            return null;
        }

        List<string> fields = [];

        if (list.Kind != JqKind.ARRAY)
        {
            if (list.Kind is not (JqKind.NULL or JqKind.DICTIONARY or JqKind.TEXT))
            {
                problem = "the list is " + list.TypeName() + ", whose items the loop never reads";

                return null;
            }

            int count = (int)JqOps.Length(list).Number;
            fields.AddRange(Enumerable.Repeat(element: string.Empty, count: count * Names.Length));

            return fields;
        }

        foreach (JqValue item in list.Items)
        {
            if (item.Kind is not (JqKind.NULL or JqKind.DICTIONARY))
            {
                fields.AddRange(Enumerable.Repeat(element: string.Empty, count: Names.Length));

                continue;
            }

            foreach (string name in Names)
            {
                fields.Add(ShellText(JqOps.Field(value: item, name: name)));
            }
        }

        return fields;
    }

    // What $(jq -r <filter>) gives for <value>: a string as itself, anything else as indented JSON, with every NUL
    // dropped (the command substitution drops them) and then the trailing newlines
    internal static string ShellText(JqValue value)
    {
        string text = value.Kind == JqKind.TEXT ? value.Text : JqFormatter.ToIndentedJson(value);

        return text.Replace(oldValue: "\0", newValue: string.Empty, comparisonType: StringComparison.Ordinal)
            .TrimEnd(NEW_LINE);
    }

    // Whether text is well-formed UTF-16 (no lone surrogate)
    internal static bool IsWellFormed(string text)
    {
        try
        {
            _ = StrictUtf8.GetByteCount(text);

            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}
