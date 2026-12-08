using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The item reads of the Workflow board conversion (#252, main-loop slice 27): the rows _ps_read_items prints for a page
// of items, and the writes and read-back mismatches _ps_copy_values takes from those rows (see ProjectStatusConversion)
internal static class ProjectStatusItems
{
    private const string COMPLETE = "Complete";
    private const char UNIT_SEPARATOR = '\u001f';

    // _ps_read_items: jq -c '.nodes[] | {id, closed: ((.content.state // "") as $s | $s == "CLOSED" or $s == "MERGED"),
    //   legacy: (.legacy.name // null), status: (.status.name // null)}'
    public static string? Rows(JqValue page, out string problem)
    {
        JqValue nodes = JqOps.Field(value: page, name: "nodes");

        if (nodes.Kind != JqKind.ARRAY)
        {
            return ProjectStatusFields.Refuse(problem: out problem, reason: "the nodes are " + nodes.TypeName());
        }

        List<string> rows = [];

        foreach (JqValue node in nodes.Items)
        {
            if (node.Kind != JqKind.DICTIONARY)
            {
                return ProjectStatusFields.Refuse(problem: out problem, reason: "an item is " + node.TypeName());
            }

            string? row = ProjectStatusFields.Json(value: Row(node), name: "an item", problem: out problem);

            if (row is null)
            {
                return null;
            }

            rows.Add(row);
        }

        return ProjectStatusFields.Answer(problem: out problem, answer: string.Concat(rows));
    }

    private static JqValue Row(JqValue node)
    {
        JqValue state = JqOps.Alternative(
            value: JqOps.Field(value: JqOps.Field(value: node, name: "content"), name: "state"),
            fallback: string.Empty
        );
        bool closed = JqBuiltins.Equal(left: state, right: "CLOSED") || JqBuiltins.Equal(left: state, right: "MERGED");

        return JqValue.FromObject([
            new(Name: "id", Value: JqOps.Field(value: node, name: "id")),
            new(Name: "closed", Value: JqValue.FromBoolean(closed)),
            new(Name: "legacy", Value: ValueName(value: JqOps.Field(value: node, name: "legacy"))),
            new(Name: "status", Value: ValueName(value: JqOps.Field(value: node, name: "status"))),
        ]);
    }

    // .<value>.name // null
    private static JqValue ValueName(JqValue value)
    {
        return JqOps.Alternative(value: JqOps.Field(value: value, name: "name"), fallback: JqValue.Null);
    }

    // _ps_copy_values: the status field, a line break, then the rows (the tool's input); the shell runs
    //   jq -rs --argjson opts <the status field's .options // []> 'def target: ...;
    //     .[] | select(target != null and target != .status)
    //     | target as $t | [.id, ([$opts[] | select(.name == $t) | .id] | first // ""), $t] | join("\u001f")'
    // over the rows. Every id and target must be a string, every option an object with a string or null id
    public static string? Writes(string input, out string problem)
    {
        int split = input.IndexOf(value: '\n', comparisonType: StringComparison.Ordinal);

        if (split < 0)
        {
            return ProjectStatusFields.Refuse(problem: out problem, reason: "the input has no line break");
        }

        IReadOnlyList<JqValue>? options = Options(field: input[..split], problem: out problem);
        IReadOnlyList<JqValue>? rows = options is null
            ? null
            : ParseRows(text: input[(split + 1)..], problem: out problem);

        if (options is null || rows is null)
        {
            return null;
        }

        List<string> lines = [];

        foreach (JqValue row in rows.Where(NeedsWrite))
        {
            string? line = WriteLine(row: row, options: options, problem: out problem);

            if (line is null)
            {
                return null;
            }

            lines.Add(line);
        }

        return ProjectStatusFields.Answer(problem: out problem, answer: string.Concat(lines));
    }

    private static string? WriteLine(JqValue row, IReadOnlyList<JqValue> options, out string problem)
    {
        JqValue id = JqOps.Field(value: row, name: "id");
        JqValue target = Target(row);

        if (id.Kind != JqKind.TEXT || target.Kind != JqKind.TEXT)
        {
            return ProjectStatusFields.Refuse(problem: out problem, reason: "an item's id or target is not a string");
        }

        JqValue? option = options.FirstOrDefault(option =>
            JqBuiltins.Equal(left: JqOps.Field(value: option, name: "name"), right: target)
        );
        JqValue optionId = option is null ? JqValue.Null : JqOps.Field(value: option, name: "id");

        if (optionId.IsTruthy && optionId.Kind != JqKind.TEXT)
        {
            return ProjectStatusFields.Refuse(problem: out problem, reason: "an option's id is not a string");
        }

        string optionText = optionId.IsTruthy ? optionId.Text : string.Empty;

        string[] parts = [id.Text, optionText, target.Text];

        if (parts.Any(static part => !IsPlain(part)))
        {
            return ProjectStatusFields.Refuse(
                problem: out problem,
                reason: "a write holds a control character or a lone surrogate"
            );
        }

        problem = string.Empty;

        return string.Join(separator: UNIT_SEPARATOR, id.Text, optionText, target.Text) + "\n";
    }

    private static bool IsPlain(string part)
    {
        return ProjectStatusConversion.PlainText(text: part, name: "a part", problem: out _) is not null;
    }

    // The status field's .options // [], every option an object
    private static IReadOnlyList<JqValue>? Options(string field, out string problem)
    {
        JqValue? root = BoardWrites.Parse(json: field, problem: out problem);

        if (root is null)
        {
            return null;
        }

        JqValue options = JqOps.Alternative(
            value: JqOps.Field(value: root, name: "options"),
            fallback: JqValue.EmptyArray
        );

        if (options.Kind != JqKind.ARRAY || options.Items.Any(static option => option.Kind != JqKind.DICTIONARY))
        {
            problem = "the options are not an array of objects";

            return null;
        }

        return options.Items;
    }

    // _ps_copy_values: jq -sc 'def target: ...; [.[] | select(target != null and target != .status) | .id]'
    // over the rows
    public static string? Mismatches(string items, out string problem)
    {
        IReadOnlyList<JqValue>? rows = ParseRows(text: items, problem: out problem);

        if (rows is null)
        {
            return null;
        }

        JqValue ids = JqValue.FromArray([
            .. rows.Where(NeedsWrite).Select(static row => JqOps.Field(value: row, name: "id")),
        ]);

        return ProjectStatusFields.Json(value: ids, name: "the mismatched ids", problem: out problem);
    }

    // target != null and target != .status
    private static bool NeedsWrite(JqValue row)
    {
        JqValue target = Target(row);

        return target.Kind != JqKind.NULL
            && !JqBuiltins.Equal(left: target, right: JqOps.Field(value: row, name: "status"));
    }

    // def target: if .closed then "Complete" else .legacy end;
    private static JqValue Target(JqValue row)
    {
        return JqOps.Field(value: row, name: "closed").IsTruthy
            ? JqValue.FromString(COMPLETE)
            : JqOps.Field(value: row, name: "legacy");
    }

    // The rows jq -s reads: one JSON object a line (blank lines skipped); anything else is refused
    private static IReadOnlyList<JqValue>? ParseRows(string text, out string problem)
    {
        List<JqValue> rows = [];

        foreach (string line in text.Split('\n').Where(static line => !IsJqWhitespace(line)))
        {
            JqValue? row = BoardWrites.Parse(json: line, problem: out problem);

            if (row is null)
            {
                return null;
            }

            if (row.Kind != JqKind.DICTIONARY)
            {
                problem = "an item is " + row.TypeName() + ", not an object";

                return null;
            }

            rows.Add(row);
        }

        problem = string.Empty;

        return rows;
    }

    // A line holding only the whitespace jq skips between JSON texts
    private static bool IsJqWhitespace(string line)
    {
        return line.All(static character => character is ' ' or '\t' or '\r');
    }
}
