using System;
using System.Collections.Generic;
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
    private const char REPLACEMENT_CHARACTER = '�';

    private static readonly string[] Names = ["id", "itemType", "repository", "priority"];

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    // Returns the fields, or null with the reason when the shell must read them itself: the list is not one JSON array,
    // an item is neither an object nor null (jq fails to index it), a field holds a NUL (the command substitution drops
    // it with a warning), U+FFFD or a lone surrogate, or the list holds U+FFFD, which may stand for bytes that are not
    // UTF-8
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

    // The same fields as a list, four an item (discovery item-gates reads them too), or null with the reason as Render
    public static IReadOnlyList<string>? Read(string items, out string problem)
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

        List<string> fields = [];

        foreach (JqValue item in list.Items)
        {
            if (item.Kind is not (JqKind.NULL or JqKind.DICTIONARY))
            {
                problem = "an item is " + item.TypeName() + ", which jq cannot index";

                return null;
            }

            foreach (string name in Names)
            {
                string? field = Field(item: item, name: name, problem: out problem);

                if (field is null)
                {
                    return null;
                }

                fields.Add(field);
            }
        }

        problem = string.Empty;

        return fields;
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

    private static string? Field(JqValue item, string name, out string problem)
    {
        return Text(value: JqOps.Field(value: item, name: name), name: name, problem: out problem);
    }

    // What $(jq -r <filter>) gives for <value>, the value of field <name>: a string as itself, anything else as
    // indented JSON, without the trailing newlines; null with the reason when the shell must read it itself
    internal static string? Text(JqValue value, string name, out string problem)
    {
        string text = value.Kind == JqKind.TEXT ? value.Text : JqFormatter.ToIndentedJson(value);

        if (text.Contains(value: NUL, comparisonType: StringComparison.Ordinal))
        {
            problem = name + " holds a NUL, which the shell's command substitution drops";

            return null;
        }

        if (text.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem = name + " holds U+FFFD, which jq also gives for a lone surrogate or bytes that are not UTF-8";

            return null;
        }

        if (!IsWellFormed(text))
        {
            problem = name + " holds a lone surrogate";

            return null;
        }

        problem = string.Empty;

        return text.TrimEnd(NEW_LINE);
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
