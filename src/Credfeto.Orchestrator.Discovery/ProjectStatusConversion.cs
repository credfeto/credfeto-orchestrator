using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The reads lib/project-status makes while it converts a Workflow board (#252, main-loop slice 27, area H
// part 2): the GraphQL responses (_ps_graphql's error check and messages, the project node, the updated field,
// a page of items and its rows and paging), the option list _ps_options_input builds and the names it keeps that
// are not states, the item writes and read-back mismatches of _ps_copy_values, and the {query, variables} body of
// each request. Each runs its jq program's steps over the input as jq 1.8.2 runs them (JqProgramRun, slice 75 of
// ~98), so it prints what jq prints, and fails (null with the reason) exactly where jq exits non-zero. The GitHub
// calls stay in the shell.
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

    // The named field of the input as the shell's jq program prints it (see each read), or null with the reason where
    // jq exits non-zero (or, for a request, where its values cannot have arrived intact)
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

        return field switch
        {
            ITEM_WRITES => ProjectStatusItems.Writes(input: input, problem: out problem),
            MISMATCHES => JqProgramRun.Slurped(
                input: input,
                program: ProjectStatusItems.Mismatches,
                problem: out problem
            ),
            _ => JqProgramRun.EachText(input: input, program: Program(field), problem: out problem),
        };
    }

    // The jq program of each read of one JSON text at a time
    private static JqProgramRun.Program Program(string field)
    {
        return field switch
        {
            HAS_ERRORS => HasErrors,
            ERROR_MESSAGES => ErrorMessages,
            PROJECT_NODE => static (root, output) =>
                output.Add(JqProgramRun.Compact(JqProgramRun.Path(root, "data", "node"))),
            UPDATED_FIELD => static (root, output) =>
                PrintCompactUnlessFalsy(
                    value: JqProgramRun.Path(root, "data", "updateProjectV2Field", "projectV2Field"),
                    output: output
                ),
            ITEMS_PAGE => static (root, output) =>
                PrintCompactUnlessFalsy(value: JqProgramRun.Path(root, "data", "node", "items"), output: output),
            ITEM_ROWS => ProjectStatusItems.Rows,
            HAS_NEXT_PAGE => static (root, output) =>
                output.Add(JqProgramRun.Raw(JqProgramRun.Path(root, "pageInfo", "hasNextPage"))),
            END_CURSOR => static (root, output) =>
                output.Add(JqProgramRun.Raw(JqProgramRun.Path(root, "pageInfo", "endCursor"))),
            RAW_ID => static (root, output) => output.Add(JqProgramRun.Raw(JqOps.Field(value: root, name: "id"))),
            OPTIONS_INPUT => ProjectStatusOptions.Input,
            _ => ProjectStatusOptions.ExtraNames,
        };
    }

    // _ps_graphql, without -e: jq -c '(.errors // []) | length > 0' (length fails on true, and is a number's size)
    private static void HasErrors(JqValue root, ICollection<string> output)
    {
        JqValue length = JqOps.Length(JqProgramRun.FieldOrEmptyArray(value: root, name: "errors"));

        output.Add(ProjectStatusFields.Boolean(JqBuiltins.Compare(left: length, right: JqValue.FromInteger(0)) > 0));
    }

    // _ps_graphql: jq -r '(.errors // [])[].message' (its error output dropped); an errors object gives its values
    private static void ErrorMessages(JqValue root, ICollection<string> output)
    {
        IReadOnlyList<JqValue> errors = JqOps.Iterate(JqProgramRun.FieldOrEmptyArray(value: root, name: "errors"));

        foreach (JqValue error in errors)
        {
            output.Add(JqProgramRun.Raw(JqOps.Field(value: error, name: "message")));
        }
    }

    // jq -c '<path> // empty': nothing for null or false, anything else as compact JSON
    private static void PrintCompactUnlessFalsy(JqValue value, ICollection<string> output)
    {
        if (value.IsTruthy)
        {
            output.Add(JqProgramRun.Compact(value));
        }
    }
}
