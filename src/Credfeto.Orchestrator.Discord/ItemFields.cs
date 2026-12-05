using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discord;

// lib/discord's discord_item_field: one field of the issue or pull request JSON gh printed, exactly as the jq program
// for that field prints it. The tool answers only when it is sure jq prints the same: no input, or one object (or
// null) whose field is a string or empty; anything jq would fail on, or print in a form it does not copy, is refused
// so bash runs jq itself
public static class ItemFields
{
    public const string Title = "title";
    public const string Labels = "labels";
    public const string Comments = "comments";
    public const string LastCommentBody = "last-comment-body";
    public const string WaitingFields = "waiting-fields";

    // Every field discord item-field --field takes
    public static IReadOnlyList<string> Names { get; } = [Comments, LastCommentBody, Labels, Title, WaitingFields];

    public static string Read(JqInput input, string field)
    {
        if (!IsKnown(field))
        {
            throw new DiscordRefusedException(
                $"--field {field} is not one of {string.Join(separator: '|', values: Names)}"
            );
        }

        if (input.Values.Count == 0)
        {
            // jq prints nothing when it reads no JSON at all, as when gh printed nothing
            return string.Empty;
        }

        if (input.Values.Count != 1)
        {
            throw new DiscordRefusedException("the input holds more than one JSON value");
        }

        JqValue item = input.Values[0];

        if (item.Kind is not (JqKind.DICTIONARY or JqKind.NULL))
        {
            throw new DiscordRefusedException($"the input is {item.TypeName()}, not an object");
        }

        return field switch
        {
            Title => RawOrEmpty(JqOps.Field(value: item, name: "title")),
            Labels => CompactOrEmptyArray(JqOps.Field(value: item, name: "labels")),
            Comments => CompactOrEmptyArray(JqOps.Field(value: item, name: "comments")),
            LastCommentBody => LastBody(JqOps.Field(value: item, name: "comments")),
            _ => Waiting(item),
        };
    }

    private static bool IsKnown(string field)
    {
        return Names.Contains(value: field, comparer: StringComparer.Ordinal);
    }

    // jq -r 'X // empty': nothing for null or false, a string as itself with jq's newline
    private static string RawOrEmpty(JqValue value)
    {
        if (!value.IsTruthy)
        {
            return string.Empty;
        }

        return PlainText(value) + "\n";
    }

    // jq -c 'X // []'
    private static string CompactOrEmptyArray(JqValue value)
    {
        return JqFormatter.ToJson(JqOps.Alternative(value: value, fallback: JqValue.EmptyArray)) + "\n";
    }

    // jq -r '(.comments // []) | last | .body // empty'
    private static string LastBody(JqValue comments)
    {
        JqValue list = JqOps.Alternative(value: comments, fallback: JqValue.EmptyArray);

        if (list.Kind != JqKind.ARRAY)
        {
            throw new DiscordRefusedException($"the comments are {list.TypeName()}, not an array");
        }

        if (list.Items.Count == 0)
        {
            return string.Empty;
        }

        JqValue last = list.Items[^1];

        if (last.Kind is not (JqKind.DICTIONARY or JqKind.NULL))
        {
            throw new DiscordRefusedException($"the last comment is {last.TypeName()}, not an object");
        }

        return RawOrEmpty(JqOps.Field(value: last, name: "body"));
    }

    // jq -r '[.title // "", .headRefName // ""] | @tsv'
    private static string Waiting(JqValue item)
    {
        return JqOps.Tsv([
                TextOrEmpty(JqOps.Field(value: item, name: "title")),
                TextOrEmpty(JqOps.Field(value: item, name: "headRefName")),
            ]) + "\n";
    }

    private static JqValue TextOrEmpty(JqValue value)
    {
        return value.IsTruthy ? JqValue.FromString(PlainText(value)) : JqValue.FromString(string.Empty);
    }

    // A string jq -r prints as the tool does: anything else (a number, true, an array or object, which jq -r prints in
    // its own forms) or a string holding NUL (which no bash variable holds) is refused
    private static string PlainText(JqValue value)
    {
        if (value.Kind != JqKind.TEXT)
        {
            throw new DiscordRefusedException($"the field is {value.TypeName()}, not a string");
        }

        if (value.Text.Contains('\0', StringComparison.Ordinal))
        {
            throw new DiscordRefusedException("the field holds NUL");
        }

        return value.Text;
    }
}
