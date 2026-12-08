using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The reads lib/project-status makes while it converts a Workflow board (#252, main-loop slice 27, area H
// part 2): the GraphQL responses (_ps_graphql's error check and messages, the project node, the updated field,
// a page of items and its rows and paging), the option list _ps_options_input builds and the names it keeps that
// are not states, the item writes and read-back mismatches of _ps_copy_values, and the {query, variables} body of
// each request. Each answers only for input whose every value it reads has a shape the answer is certain for;
// anything else is refused, null with the reason, and the shell runs its jq program instead. The GitHub calls
// stay in the shell.
public static class ProjectStatusConversion
{
    private const string DELETE_FIELD_REQUEST = "delete-field-request";
    private const string DELETE_WORKFLOW_REQUEST = "delete-workflow-request";
    private const string END_CURSOR = "end-cursor";
    private const string ERROR_MESSAGES = "error-messages";
    private const string EXTRA_OPTION_NAMES = "extra-option-names";
    private const string HAS_ERRORS = "has-errors";
    private const string HAS_NEXT_PAGE = "has-next-page";
    private const string ITEM_ROWS = "item-rows";
    private const string ITEM_WRITES = "item-writes";
    private const string ITEMS_PAGE = "items-page";
    private const string MISMATCHES = "mismatches";
    private const string OPTIONS_INPUT = "options-input";
    private const string PROJECT_NODE = "project-node";
    private const string RAW_ID = "raw-id";
    private const string READ_ITEMS_REQUEST = "read-items-request";
    private const string READ_PROJECT_REQUEST = "read-project-request";
    private const string SET_ITEM_REQUEST = "set-item-request";
    private const string UPDATE_FIELD_REQUEST = "update-field-request";
    private const string UPDATED_FIELD = "updated-field";

    // The fields Field reads, sorted
    public static IReadOnlyList<string> FieldNames { get; } =
    [
        DELETE_FIELD_REQUEST,
        DELETE_WORKFLOW_REQUEST,
        END_CURSOR,
        ERROR_MESSAGES,
        EXTRA_OPTION_NAMES,
        HAS_ERRORS,
        HAS_NEXT_PAGE,
        ITEM_ROWS,
        ITEM_WRITES,
        ITEMS_PAGE,
        MISMATCHES,
        OPTIONS_INPUT,
        PROJECT_NODE,
        RAW_ID,
        READ_ITEMS_REQUEST,
        READ_PROJECT_REQUEST,
        SET_ITEM_REQUEST,
        UPDATE_FIELD_REQUEST,
        UPDATED_FIELD,
    ];

    public static bool IsField(string field)
    {
        return FieldNames.Contains(value: field, comparer: StringComparer.Ordinal);
    }

    // The named field of the input as the shell's jq program prints it (see each read)
    public static string? Field(string input, string field, out string problem)
    {
        if (!IsField(field))
        {
            return ProjectStatusFields.Refuse(problem: out problem, reason: "there is no field " + field);
        }

        if (ProjectStatusRequests.IsRequest(field))
        {
            return ProjectStatusRequests.Body(values: input, field: field, problem: out problem);
        }

        try
        {
            return field switch
            {
                ITEM_WRITES => ProjectStatusItems.Writes(input: input, problem: out problem),
                MISMATCHES => ProjectStatusItems.Mismatches(items: input, problem: out problem),
                _ => OneDocument(json: input, field: field, problem: out problem),
            };
        }
        catch (JqException exception)
        {
            // jq fails on this input (a value along a path that is not an object, or one it cannot iterate)
            return ProjectStatusFields.Refuse(
                problem: out problem,
                reason: "jq fails on the input: " + exception.Message
            );
        }
    }

    // The reads of one JSON text
    private static string? OneDocument(string json, string field, out string problem)
    {
        JqValue? root = BoardWrites.Parse(json: json, problem: out problem);

        if (root is null)
        {
            return null;
        }

        bool anyRoot = StringComparer.Ordinal.Equals(x: field, y: EXTRA_OPTION_NAMES);

        if (!anyRoot && root.Kind is not (JqKind.DICTIONARY or JqKind.NULL))
        {
            return ProjectStatusFields.Refuse(
                problem: out problem,
                reason: "the input is " + root.TypeName() + ", not an object"
            );
        }

        return field switch
        {
            HAS_ERRORS => HasErrors(root: root, problem: out problem),
            ERROR_MESSAGES => ErrorMessages(root: root, problem: out problem),
            PROJECT_NODE => NodeOrNull(value: Path(root, "data", "node"), problem: out problem),
            UPDATED_FIELD => ObjectOrEmpty(
                value: Path(root, "data", "updateProjectV2Field", "projectV2Field"),
                problem: out problem
            ),
            ITEMS_PAGE => ObjectOrEmpty(value: Path(root, "data", "node", "items"), problem: out problem),
            ITEM_ROWS => ProjectStatusItems.Rows(page: root, problem: out problem),
            HAS_NEXT_PAGE => RawValue(value: Path(root, "pageInfo", "hasNextPage"), problem: out problem),
            END_CURSOR => RawValue(value: Path(root, "pageInfo", "endCursor"), problem: out problem),
            RAW_ID => RawValue(value: JqOps.Field(value: root, name: "id"), problem: out problem),
            OPTIONS_INPUT => ProjectStatusOptions.Input(field: root, problem: out problem),
            _ => ProjectStatusOptions.ExtraNames(options: root, problem: out problem),
        };
    }

    // _ps_graphql: jq -e '(.errors // []) | length > 0', printed as true or false
    private static string? HasErrors(JqValue root, out string problem)
    {
        JqValue errors = JqOps.Field(value: root, name: "errors");

        bool any = errors.Kind switch
        {
            JqKind.NULL or JqKind.FALSE => false,
            JqKind.ARRAY => errors.Items.Count != 0,
            JqKind.DICTIONARY => errors.Properties.Count != 0,
            JqKind.TEXT => errors.Text.Length != 0,
            _ => throw new JqException("the errors are " + errors.TypeName()),
        };

        return ProjectStatusFields.Answer(problem: out problem, answer: ProjectStatusFields.Boolean(any));
    }

    // _ps_graphql: jq -r '(.errors // [])[].message' (its error output dropped)
    private static string? ErrorMessages(JqValue root, out string problem)
    {
        JqValue errors = JqOps.Alternative(
            value: JqOps.Field(value: root, name: "errors"),
            fallback: JqValue.EmptyArray
        );

        if (errors.Kind != JqKind.ARRAY)
        {
            return ProjectStatusFields.Refuse(problem: out problem, reason: "the errors are " + errors.TypeName());
        }

        List<string> lines = [];

        foreach (JqValue error in errors.Items)
        {
            if (error.Kind is not (JqKind.DICTIONARY or JqKind.NULL))
            {
                return ProjectStatusFields.Refuse(problem: out problem, reason: "an error is " + error.TypeName());
            }

            string? line = RawValue(value: JqOps.Field(value: error, name: "message"), problem: out problem);

            if (line is null)
            {
                return null;
            }

            lines.Add(line);
        }

        return ProjectStatusFields.Answer(problem: out problem, answer: string.Concat(lines));
    }

    // jq -c of a path that must be an object or null: the object, or null
    private static string? NodeOrNull(JqValue value, out string problem)
    {
        return value.Kind switch
        {
            JqKind.NULL => ProjectStatusFields.Answer(problem: out problem, answer: "null\n"),
            JqKind.DICTIONARY => ProjectStatusFields.Json(value: value, name: "the node", problem: out problem),
            _ => ProjectStatusFields.Refuse(problem: out problem, reason: "the node is " + value.TypeName()),
        };
    }

    // jq -c '<path> // empty' of a path that must be an object, null or false
    private static string? ObjectOrEmpty(JqValue value, out string problem)
    {
        return value.Kind switch
        {
            JqKind.NULL or JqKind.FALSE => ProjectStatusFields.Answer(problem: out problem, answer: string.Empty),
            JqKind.DICTIONARY => ProjectStatusFields.Json(value: value, name: "the value", problem: out problem),
            _ => ProjectStatusFields.Refuse(problem: out problem, reason: "the value is " + value.TypeName()),
        };
    }

    // .a.b.c: every step through an object or null, as jq reads it (JqOps.Field throws on anything else)
    private static JqValue Path(JqValue root, params string[] names)
    {
        return names.Aggregate(seed: root, func: static (value, name) => JqOps.Field(value: value, name: name));
    }

    // jq -r of a value printed on its own line: null, true and false as themselves, a string as its text; anything
    // else (a number, an array or object jq -r prints as indented JSON) is refused
    internal static string? RawValue(JqValue value, out string problem)
    {
        return value.Kind switch
        {
            JqKind.NULL => ProjectStatusFields.Answer(problem: out problem, answer: "null\n"),
            JqKind.TRUE => ProjectStatusFields.Answer(problem: out problem, answer: "true\n"),
            JqKind.FALSE => ProjectStatusFields.Answer(problem: out problem, answer: "false\n"),
            JqKind.TEXT => PlainText(text: value.Text, name: "the value", problem: out problem) is { } text
                ? text + "\n"
                : null,
            _ => ProjectStatusFields.Refuse(problem: out problem, reason: "the value is " + value.TypeName()),
        };
    }

    // Text printed as itself, refused when it holds a control character or a lone surrogate
    internal static string? PlainText(string text, string name, out string problem)
    {
        if (text.Any(char.IsControl) || !WorkItemFields.IsWellFormed(text))
        {
            return ProjectStatusFields.Refuse(
                problem: out problem,
                reason: name + " holds a control character or a lone surrogate"
            );
        }

        problem = string.Empty;

        return text;
    }
}
