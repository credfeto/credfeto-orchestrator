using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The reads lib/project-status and lib/workflow-board make of a Workflow board to decide whether its built-in Status
// field already carries the ten workflow states (#252, main-loop slice 26): the board shape project_status_board_shape
// prints from the discovery query's project node, whether that shape is converted (project_status_is_converted), and the
// values the conversion and the discovery take from it. Each answers only for input whose every value it reads has a
// shape the answer is certain for; anything else (a value jq would fail on, a number jq may print another way, text
// that may not be UTF-8) is refused, null with the reason, and the shell runs its jq program instead. The GitHub calls
// and the conversion's writes stay in the shell.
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

    // The named field of the JSON as the shell's jq program prints it (see each read). converted and has-all-states
    // print "true" or "false", as jq -e prints them; the shell takes "true" as jq -e's exit status 0
    public static string? Field(string json, string field, out string problem)
    {
        if (!IsField(field))
        {
            return Refuse(problem: out problem, reason: "there is no field " + field);
        }

        JqValue? root = BoardWrites.Parse(json: json, problem: out problem);

        if (root is null)
        {
            return null;
        }

        if (root.Kind is not (JqKind.DICTIONARY or JqKind.NULL))
        {
            return Refuse(problem: out problem, reason: "the input is " + root.TypeName() + ", not an object");
        }

        try
        {
            return field switch
            {
                BOARD_SHAPE => BoardShape(root: root, problem: out problem),
                CONVERTED => Converted(board: root, problem: out problem),
                HAS_ALL_STATES => Boolean(HasAllStates(field: root)),
                ID => RawText(value: JqOps.Field(value: root, name: "id"), name: "the id", problem: out problem),
                LEGACY_ID => RawText(
                    value: JqOps.Field(value: JqOps.Field(value: root, name: "legacy"), name: "id"),
                    name: "the legacy field's id",
                    problem: out problem
                ),
                REMOVED_WORKFLOW_ID => RemovedWorkflowId(board: root, problem: out problem),
                STATUS => Status(board: root, problem: out problem),
                STATUS_ID => StatusId(board: root, problem: out problem),
                _ => StatusNode(board: root, problem: out problem),
            };
        }
        catch (JqException exception)
        {
            // jq fails on this input (a value along a path that is not an object, or one it cannot iterate)
            return Refuse(problem: out problem, reason: "jq fails on the input: " + exception.Message);
        }
    }

    // project_status_board_shape:
    //   jq -c --arg legacy "Workflow Status"
    //     '{status: ([(.fields.nodes // [])[] | select(.name? == "Status")] | first),
    //       legacy: ([(.fields.nodes // [])[] | select(.name? == $legacy)] | first),
    //       workflows: (.workflows.nodes // [])}'
    private static string? BoardShape(JqValue root, out string problem)
    {
        JqValue nodes = JqOps.Alternative(
            value: JqOps.Field(value: JqOps.Field(value: root, name: "fields"), name: "nodes"),
            fallback: JqValue.EmptyArray
        );

        if (nodes.Kind != JqKind.ARRAY)
        {
            return Refuse(problem: out problem, reason: "the fields' nodes are " + nodes.TypeName() + ", not an array");
        }

        JqValue workflows = JqOps.Alternative(
            value: JqOps.Field(value: JqOps.Field(value: root, name: "workflows"), name: "nodes"),
            fallback: JqValue.EmptyArray
        );

        JqValue shape = JqValue.FromObject([
            new(Name: "status", Value: FirstNamed(nodes: nodes, name: STATUS_FIELD)),
            new(Name: "legacy", Value: FirstNamed(nodes: nodes, name: LEGACY_FIELD)),
            new(Name: "workflows", Value: workflows),
        ]);

        return Json(value: shape, name: "the board shape", problem: out problem);
    }

    // project_status_is_converted:
    //   jq -e --argjson names <the states> 'def has_all_states($names): ...;
    //     (.status // {} | has_all_states($names))
    //       and (.legacy == null)
    //       and (([(.workflows // [])[] | select(.name == $wf and .enabled)] | length) == 0)'
    // Every part is read, so input jq would only fail on in a part its `and` skips is refused too
    private static string? Converted(JqValue board, out string problem)
    {
        JqValue status = JqOps.Alternative(
            value: JqOps.Field(value: board, name: "status"),
            fallback: JqValue.FromObject([])
        );

        if (status.Kind != JqKind.DICTIONARY)
        {
            return Refuse(problem: out problem, reason: "the Status field is " + status.TypeName() + ", not an object");
        }

        bool hasAllStates = HasAllStates(status);
        bool noLegacy = JqOps.Field(value: board, name: "legacy").Kind == JqKind.NULL;
        IReadOnlyList<JqValue> removed = EnabledRemovedWorkflows(board);

        problem = string.Empty;

        return Boolean(hasAllStates && noLegacy && removed.Count == 0);
    }

    // def has_all_states($names): ([(.options // [])[].name]) as $have | all($names[]; . as $n | $have | index($n) != null)
    private static bool HasAllStates(JqValue field)
    {
        JqValue options = JqOps.Alternative(
            value: JqOps.Field(value: field, name: "options"),
            fallback: JqValue.EmptyArray
        );

        if (options.Kind != JqKind.ARRAY)
        {
            // jq iterates an object's values in an order this read does not reproduce
            throw new JqException("the options are " + options.TypeName() + ", not an array");
        }

        IReadOnlyList<JqValue> have =
        [
            .. options.Items.Select(static option => JqOps.Field(value: option, name: "name")),
        ];

        return States.All(state => have.Any(name => JqBuiltins.Equal(left: name, right: state)));
    }

    // jq -c '.status // empty' (project_status_convert)
    private static string? Status(JqValue board, out string problem)
    {
        JqValue status = JqOps.Field(value: board, name: "status");

        if (!status.IsTruthy)
        {
            problem = string.Empty;

            return string.Empty;
        }

        return status.Kind == JqKind.DICTIONARY
            ? Json(value: status, name: "the Status field", problem: out problem)
            : Refuse(problem: out problem, reason: "the Status field is " + status.TypeName() + ", not an object");
    }

    // jq -c '.status' (the discovery in lib/workflow-board, for a converted board)
    private static string? StatusNode(JqValue board, out string problem)
    {
        JqValue status = JqOps.Field(value: board, name: "status");

        return status.Kind switch
        {
            JqKind.NULL => Answer(problem: out problem, answer: "null" + NEW_LINE),
            JqKind.DICTIONARY => Json(value: status, name: "the Status field", problem: out problem),
            _ => Refuse(problem: out problem, reason: "the Status field is " + status.TypeName() + ", not an object"),
        };
    }

    // jq -r '.status // empty | .id // empty' (the discovery in lib/workflow-board)
    private static string? StatusId(JqValue board, out string problem)
    {
        JqValue status = JqOps.Field(value: board, name: "status");

        if (!status.IsTruthy)
        {
            problem = string.Empty;

            return string.Empty;
        }

        return RawText(
            value: JqOps.Field(value: status, name: "id"),
            name: "the Status field's id",
            problem: out problem
        );
    }

    // jq -r --arg wf "Pull request linked to issue"
    //   '[(.workflows // [])[] | select(.name == $wf and .enabled) | .id] | first // empty' (project_status_convert)
    private static string? RemovedWorkflowId(JqValue board, out string problem)
    {
        IReadOnlyList<JqValue> removed = EnabledRemovedWorkflows(board);
        JqValue first = removed.Count == 0 ? JqValue.Null : JqOps.Field(value: removed[0], name: "id");

        return RawText(value: first, name: "the workflow's id", problem: out problem);
    }

    // (.workflows // [])[] | select(.name == $wf and .enabled)
    private static IReadOnlyList<JqValue> EnabledRemovedWorkflows(JqValue board)
    {
        JqValue workflows = JqOps.Alternative(
            value: JqOps.Field(value: board, name: "workflows"),
            fallback: JqValue.EmptyArray
        );

        if (workflows.Kind != JqKind.ARRAY)
        {
            throw new JqException("the workflows are " + workflows.TypeName() + ", not an array");
        }

        return
        [
            .. workflows.Items.Where(static workflow =>
                JqBuiltins.Equal(left: JqOps.Field(value: workflow, name: "name"), right: REMOVED_WORKFLOW)
                && JqOps.Field(value: workflow, name: "enabled").IsTruthy
            ),
        ];
    }

    // [nodes[] | select(.name? == $name)] | first: .name? of a value that is not an object or null gives nothing
    private static JqValue FirstNamed(JqValue nodes, string name)
    {
        return nodes.Items.FirstOrDefault(node =>
            node.Kind == JqKind.DICTIONARY
            && JqBuiltins.Equal(left: JqOps.Field(value: node, name: "name"), right: name)
        ) ?? JqValue.Null;
    }

    // `<value> // empty` printed by jq -r: nothing for null or false, a string as itself on a line
    private static string? RawText(JqValue value, string name, out string problem)
    {
        if (!value.IsTruthy)
        {
            problem = string.Empty;

            return string.Empty;
        }

        if (value.Kind != JqKind.TEXT)
        {
            return Refuse(problem: out problem, reason: name + " is " + value.TypeName() + ", not a string");
        }

        if (value.Text.Any(char.IsControl) || !WorkItemFields.IsWellFormed(value.Text))
        {
            return Refuse(problem: out problem, reason: name + " holds a control character or a lone surrogate");
        }

        problem = string.Empty;

        return value.Text + NEW_LINE;
    }

    // A value printed by jq -c, on a line. A number is refused: jq prints some literals other than as written
    internal static string? Json(JqValue value, string name, out string problem)
    {
        if (HoldsNumber(value))
        {
            return Refuse(problem: out problem, reason: name + " holds a number");
        }

        problem = string.Empty;

        return JqFormatter.ToJson(value) + NEW_LINE;
    }

    private static bool HoldsNumber(JqValue value)
    {
        return value.Kind switch
        {
            JqKind.NUMBER => true,
            JqKind.ARRAY => value.Items.Any(HoldsNumber),
            JqKind.DICTIONARY => value.Properties.Any(static property => HoldsNumber(property.Value)),
            _ => false,
        };
    }

    internal static string Boolean(bool value)
    {
        return (value ? "true" : "false") + NEW_LINE;
    }

    internal static string Answer(out string problem, string answer)
    {
        problem = string.Empty;

        return answer;
    }

    internal static string? Refuse(out string problem, string reason)
    {
        problem = reason;

        return null;
    }
}
