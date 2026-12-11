using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The reads lib/project-status and lib/workflow-board make of a Workflow board to decide whether its built-in Status
// field already carries the ten workflow states (#252, main-loop slice 26): the board shape project_status_board_shape
// prints from the discovery query's project node, whether that shape is converted (project_status_is_converted), and
// the values the conversion and the discovery take from it. Each runs its jq program's steps over the input as jq
// 1.8.2 runs them (JqProgramRun, slice 75 of ~98), so it prints what jq prints, and fails (null with the reason)
// exactly where jq exits non-zero. The GitHub calls and the conversion's writes stay in the shell.
public static class ProjectStatusFields
{
    private const string NEW_LINE = "\n";

    private const string BOARD_SHAPE = "board-shape";
    private const string CONVERTED = "converted";
    private const string HAS_ALL_STATES = "has-all-states";
    private const string ID = "id";
    private const string LEGACY_ID = "legacy-id";
    private const string REMOVED_WORKFLOW_ID = "removed-workflow-id";
    private const string STATUS = "status";
    private const string STATUS_ID = "status-id";
    private const string STATUS_NODE = "status-node";

    // The built-in field, the field every board used before #1519 (PROJECT_STATUS_LEGACY_FIELD) and the Default Workflow
    // the conversion deletes (PROJECT_STATUS_REMOVED_WORKFLOW)
    private const string STATUS_FIELD = "Status";
    private const string LEGACY_FIELD = "Workflow Status";
    private const string REMOVED_WORKFLOW = "Pull request linked to issue";

    // The ten workflow states (PROJECT_STATUS_OPTIONS), in board order
    private static readonly IReadOnlyList<string> States =
    [
        "Not Started",
        "Planning",
        "Approved",
        "Development",
        "AI Simplify",
        "AI Review",
        "AI Security Review",
        "AI Coverage",
        "Human Review",
        "Complete",
    ];

    // The fields Field reads, sorted
    public static IReadOnlyList<string> FieldNames { get; } =
    [BOARD_SHAPE, CONVERTED, HAS_ALL_STATES, ID, LEGACY_ID, REMOVED_WORKFLOW_ID, STATUS, STATUS_ID, STATUS_NODE];

    public static bool IsField(string field)
    {
        return FieldNames.Contains(value: field, comparer: StringComparer.Ordinal);
    }

    // The named field of the JSON as the shell's jq program prints it (see each read), or null with the reason where
    // jq exits non-zero. converted and has-all-states print true or false, as jq prints them without -e; the shell
    // takes "true" as jq -e's exit status 0
    public static string? Field(string json, string field, out string problem)
    {
        if (!IsField(field))
        {
            return Refuse(problem: out problem, reason: "there is no field " + field);
        }

        JqProgramRun.Program program = field switch
        {
            BOARD_SHAPE => BoardShape,
            CONVERTED => Converted,
            HAS_ALL_STATES => static (root, output) => output.Add(Boolean(HasAllStates(root))),
            ID => static (root, output) =>
                PrintRawUnlessFalsy(value: JqOps.Field(value: root, name: "id"), output: output),
            LEGACY_ID => static (root, output) =>
                PrintRawUnlessFalsy(value: JqProgramRun.Path(root, "legacy", "id"), output: output),
            REMOVED_WORKFLOW_ID => RemovedWorkflowId,
            STATUS => Status,
            STATUS_ID => StatusId,
            _ => static (root, output) => output.Add(JqProgramRun.Compact(JqOps.Field(value: root, name: "status"))),
        };

        return JqProgramRun.EachText(input: json, program: program, problem: out problem);
    }

    // project_status_board_shape:
    //   jq -c --arg legacy "Workflow Status"
    //     '{status: ([(.fields.nodes // [])[] | select(.name? == "Status")] | first),
    //       legacy: ([(.fields.nodes // [])[] | select(.name? == $legacy)] | first),
    //       workflows: (.workflows.nodes // [])}'
    private static void BoardShape(JqValue root, ICollection<string> output)
    {
        IReadOnlyList<JqValue> nodes = JqOps.Iterate(
            JqOps.Alternative(value: JqProgramRun.Path(root, "fields", "nodes"), fallback: JqValue.EmptyArray)
        );
        JqValue status = FirstNamed(nodes: nodes, name: STATUS_FIELD);
        JqValue legacy = FirstNamed(nodes: nodes, name: LEGACY_FIELD);
        JqValue workflows = JqOps.Alternative(
            value: JqProgramRun.Path(root, "workflows", "nodes"),
            fallback: JqValue.EmptyArray
        );

        output.Add(
            JqProgramRun.Compact(
                JqValue.FromObject([
                    new(Name: "status", Value: status),
                    new(Name: "legacy", Value: legacy),
                    new(Name: "workflows", Value: workflows),
                ])
            )
        );
    }

    // project_status_is_converted, without -e:
    //   jq -c --argjson names <the states> 'def has_all_states($names): ...;
    //     (.status // {} | has_all_states($names))
    //       and (.legacy == null)
    //       and (([(.workflows // [])[] | select(.name == $wf and .enabled)] | length) == 0)'
    // and stops at the first part that is false, so a later part jq would fail on is never read
    private static void Converted(JqValue board, ICollection<string> output)
    {
        JqValue status = JqOps.Alternative(
            value: JqOps.Field(value: board, name: "status"),
            fallback: JqValue.FromObject([])
        );

        bool converted =
            HasAllStates(status)
            && JqOps.Field(value: board, name: "legacy").Kind == JqKind.NULL
            && EnabledRemovedWorkflows(board).Count == 0;

        output.Add(Boolean(converted));
    }

    // def has_all_states($names):
    //   ([(.options // [])[].name]) as $have | all($names[]; . as $n | $have | index($n) != null)
    // (an options object gives its values)
    private static bool HasAllStates(JqValue field)
    {
        JqValue have = JqValue.FromArray([
            .. JqOps
                .Iterate(JqProgramRun.FieldOrEmptyArray(value: field, name: "options"))
                .Select(static option => JqOps.Field(value: option, name: "name")),
        ]);

        return States.All(state => JqBuiltins.HasIndex(value: have, item: JqValue.FromString(state)));
    }

    // jq -c '.status // empty' (project_status_convert)
    private static void Status(JqValue board, ICollection<string> output)
    {
        JqValue status = JqOps.Field(value: board, name: "status");

        if (status.IsTruthy)
        {
            output.Add(JqProgramRun.Compact(status));
        }
    }

    // jq -r '.status // empty | .id // empty' (the discovery in lib/workflow-board)
    private static void StatusId(JqValue board, ICollection<string> output)
    {
        JqValue status = JqOps.Field(value: board, name: "status");

        if (status.IsTruthy)
        {
            PrintRawUnlessFalsy(value: JqOps.Field(value: status, name: "id"), output: output);
        }
    }

    // jq -r --arg wf "Pull request linked to issue"
    //   '[(.workflows // [])[] | select(.name == $wf and .enabled) | .id] | first // empty' (project_status_convert)
    private static void RemovedWorkflowId(JqValue board, ICollection<string> output)
    {
        JqValue ids = JqValue.FromArray([
            .. EnabledRemovedWorkflows(board).Select(static workflow => JqOps.Field(value: workflow, name: "id")),
        ]);

        PrintRawUnlessFalsy(value: JqProgramRun.First(ids), output: output);
    }

    // (.workflows // [])[] | select(.name == $wf and .enabled): .enabled is read only for a workflow of that name
    private static IReadOnlyList<JqValue> EnabledRemovedWorkflows(JqValue board)
    {
        return
        [
            .. JqOps
                .Iterate(JqProgramRun.FieldOrEmptyArray(value: board, name: "workflows"))
                .Where(static workflow =>
                    JqBuiltins.Equal(left: JqOps.Field(value: workflow, name: "name"), right: REMOVED_WORKFLOW)
                    && JqOps.Field(value: workflow, name: "enabled").IsTruthy
                ),
        ];
    }

    // [nodes[] | select(.name? == $name)] | first: .name? of a value that is not an object or null gives nothing
    private static JqValue FirstNamed(IReadOnlyList<JqValue> nodes, string name)
    {
        return nodes.FirstOrDefault(node =>
            node.Kind == JqKind.DICTIONARY
            && JqBuiltins.Equal(left: JqOps.Field(value: node, name: "name"), right: name)
        ) ?? JqValue.Null;
    }

    // `<value> // empty` printed by jq -r: nothing for null or false, anything else as jq -r prints it
    private static void PrintRawUnlessFalsy(JqValue value, ICollection<string> output)
    {
        if (value.IsTruthy)
        {
            output.Add(JqProgramRun.Raw(value));
        }
    }

    internal static string Boolean(bool value)
    {
        return (value ? "true" : "false") + NEW_LINE;
    }

    internal static string? Refuse(out string problem, string reason)
    {
        problem = reason;

        return null;
    }
}
