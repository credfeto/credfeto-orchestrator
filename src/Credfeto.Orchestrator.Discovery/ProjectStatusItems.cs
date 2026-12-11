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
    private const char NEW_LINE = '\n';
    private const string UNIT_SEPARATOR = "\u001f";

    // _ps_read_items: jq -c '.nodes[] | {id, closed: ((.content.state // "") as $s | $s == "CLOSED" or $s == "MERGED"),
    //   legacy: (.legacy.name // null), status: (.status.name // null)}', a row printed as each item is read
    public static void Rows(JqValue page, ICollection<string> output)
    {
        foreach (JqValue node in JqOps.Iterate(JqOps.Field(value: page, name: "nodes")))
        {
            output.Add(JqProgramRun.Compact(Row(node)));
        }
    }

    private static JqValue Row(JqValue node)
    {
        JqValue id = JqOps.Field(value: node, name: "id");
        JqValue state = JqOps.Alternative(value: JqProgramRun.Path(node, "content", "state"), fallback: string.Empty);
        bool closed = JqBuiltins.Equal(left: state, right: "CLOSED") || JqBuiltins.Equal(left: state, right: "MERGED");

        return JqValue.FromObject([
            new(Name: "id", Value: id),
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

    // _ps_copy_values: the status field, a line break, then the rows (the tool's input; with no line break the whole
    // input is both, as the parity cases split it); the shell runs
    //   jq -rs --argjson opts "$(printf '%s' <the status field> | jq -c '.options // []')" 'def target: ...;
    //     .[] | select(target != null and target != .status)
    //     | target as $t | [.id, ([$opts[] | select(.name == $t) | .id] | first // ""), $t] | join("\u001f")'
    // over the rows. The inner jq's exit status is not checked: what it printed, its trailing newlines dropped, must be
    // exactly one JSON text for --argjson, or jq fails before it reads the rows
    public static string? Writes(string input, out string problem)
    {
        int split = input.IndexOf(NEW_LINE, StringComparison.Ordinal);
        string field = split < 0 ? input : input[..split];
        string rows = split < 0 ? input : input[(split + 1)..];

        JqValue? options = JqTextInput.Single(
            text: OptionsArgument(field),
            subject: "the status field's options",
            problem: out problem
        );

        if (options is null)
        {
            return null;
        }

        return JqProgramRun.Slurped(
            input: rows,
            program: (items, output) => WriteLines(items: items, options: options, output: output),
            problem: out problem
        );
    }

    // $(printf '%s' <the status field> | jq -c '.options // []'): each text's options, those jq could read, before
    // any text that is not JSON, without the trailing newlines
    private static string OptionsArgument(string field)
    {
        List<string> printed = [];

        foreach (JqValue text in JqTextInput.Read(field).Values)
        {
            try
            {
                printed.Add(JqProgramRun.Compact(JqProgramRun.FieldOrEmptyArray(value: text, name: "options")));
            }
            catch (JqException)
            {
                // jq goes on to the next text; its error output is not read
            }
        }

        return string.Concat(printed).TrimEnd(NEW_LINE);
    }

    private static void WriteLines(JqValue items, JqValue options, ICollection<string> output)
    {
        foreach (JqValue row in JqOps.Iterate(items).Where(NeedsWrite))
        {
            JqValue target = Target(row);
            JqValue id = JqOps.Field(value: row, name: "id");
            JqValue optionId = JqOps.Alternative(
                value: JqProgramRun.First(
                    JqValue.FromArray([
                        .. JqOps
                            .Iterate(options)
                            .Where(option =>
                                JqBuiltins.Equal(left: JqOps.Field(value: option, name: "name"), right: target)
                            )
                            .Select(static option => JqOps.Field(value: option, name: "id")),
                    ])
                ),
                fallback: string.Empty
            );

            string write = JqOps.Join(values: [id, optionId, target], separator: UNIT_SEPARATOR);

            output.Add(JqProgramRun.Raw(JqValue.FromString(write)));
        }
    }

    // _ps_copy_values: jq -sc 'def target: ...; [.[] | select(target != null and target != .status) | .id]'
    // over the rows
    public static void Mismatches(JqValue items, ICollection<string> output)
    {
        JqValue ids = JqValue.FromArray([
            .. JqOps.Iterate(items).Where(NeedsWrite).Select(static row => JqOps.Field(value: row, name: "id")),
        ]);

        output.Add(JqProgramRun.Compact(ids));
    }

    // target != null and target != .status
    private static bool NeedsWrite(JqValue row)
    {
        return !JqBuiltins.Equal(left: Target(row), right: JqValue.Null)
            && !JqBuiltins.Equal(left: Target(row), right: JqOps.Field(value: row, name: "status"));
    }

    // def target: if .closed then "Complete" else .legacy end;
    private static JqValue Target(JqValue row)
    {
        return JqOps.Field(value: row, name: "closed").IsTruthy
            ? JqValue.FromString(COMPLETE)
            : JqOps.Field(value: row, name: "legacy");
    }
}
