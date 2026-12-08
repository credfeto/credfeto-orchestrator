using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The {query, variables} body of each GraphQL request the Workflow board conversion sends (#252, main-loop slice 27;
// see ProjectStatusConversion), as jq -cn prints it. The values arrive on stdin joined by the ASCII unit separator,
// in the order of the request's variables; a value holding a control character, U+FFFD or a lone surrogate is
// refused, as is a count other than the request's, so a value can never carry a separator of its own
internal static class ProjectStatusRequests
{
    private const char SEPARATOR = '\u001f';

    private const string READ_PROJECT_QUERY =
        "query($p:ID!){node(id:$p){... on ProjectV2{fields(first:50){nodes{... on ProjectV2SingleSelectField{id name "
        + "options{id name color description}}}} workflows(first:30){nodes{id name enabled}}}}}";

    private const string UPDATE_FIELD_QUERY =
        "mutation($f:ID!,$o:[ProjectV2SingleSelectFieldOptionInput!]!){updateProjectV2Field(input:{fieldId:$f,"
        + "singleSelectOptions:$o}){projectV2Field{... on ProjectV2SingleSelectField{id name options{id name color "
        + "description}}}}}";

    private const string READ_ITEMS_QUERY =
        "query($p:ID!,$c:String,$legacy:String!){node(id:$p){... on ProjectV2{items(first:100,after:$c){pageInfo{"
        + "hasNextPage endCursor} nodes{id content{... on Issue{state} ... on PullRequest{state}} legacy:"
        + "fieldValueByName(name:$legacy){... on ProjectV2ItemFieldSingleSelectValue{name}} status:fieldValueByName("
        + "name:\"Status\"){... on ProjectV2ItemFieldSingleSelectValue{name}}}}}}}";

    private const string SET_ITEM_QUERY =
        "mutation($p:ID!,$i:ID!,$f:ID!,$o:String!){updateProjectV2ItemFieldValue(input:{projectId:$p,itemId:$i,"
        + "fieldId:$f,value:{singleSelectOptionId:$o}}){projectV2Item{id}}}";

    private const string DELETE_FIELD_QUERY =
        "mutation($f:ID!){deleteProjectV2Field(input:{fieldId:$f}){projectV2Field{... on ProjectV2SingleSelectField"
        + "{id}}}}";

    private const string DELETE_WORKFLOW_QUERY =
        "mutation($w:ID!){deleteProjectV2Workflow(input:{workflowId:$w}){deletedWorkflowId}}";

    // Each request: its query and its variables' names, in the order their values arrive
    private static readonly IReadOnlyDictionary<string, (string Query, string[] Names)> Requests = new Dictionary<
        string,
        (string Query, string[] Names)
    >(StringComparer.Ordinal)
    {
        ["read-project-request"] = (READ_PROJECT_QUERY, ["p"]),
        ["update-field-request"] = (UPDATE_FIELD_QUERY, ["f", "o"]),
        ["read-items-request"] = (READ_ITEMS_QUERY, ["p", "c", "legacy"]),
        ["set-item-request"] = (SET_ITEM_QUERY, ["p", "i", "f", "o"]),
        ["delete-field-request"] = (DELETE_FIELD_QUERY, ["f"]),
        ["delete-workflow-request"] = (DELETE_WORKFLOW_QUERY, ["w"]),
    };

    public static bool IsRequest(string field)
    {
        return Requests.ContainsKey(field);
    }

    public static string? Body(string values, string field, out string problem)
    {
        (string query, string[] names) = Requests[field];
        string[] parts = values.Split(SEPARATOR);

        if (parts.Length != names.Length)
        {
            return ProjectStatusFields.Refuse(
                problem: out problem,
                reason: "expected "
                    + names.Length.ToString(CultureInfo.InvariantCulture)
                    + " value(s), not "
                    + parts.Length.ToString(CultureInfo.InvariantCulture)
            );
        }

        if (!parts.All(IsPlainValue))
        {
            return ProjectStatusFields.Refuse(
                problem: out problem,
                reason: "a value is not UTF-8 or holds a control character or a lone surrogate"
            );
        }

        JqValue? variables = Variables(field: field, names: names, parts: parts, problem: out problem);

        if (variables is null)
        {
            return null;
        }

        JqValue body = JqValue.FromObject([
            new(Name: "query", Value: JqValue.FromString(query)),
            new(Name: "variables", Value: variables),
        ]);

        return ProjectStatusFields.Json(value: body, name: "the request", problem: out problem);
    }

    private static bool IsPlainValue(string value)
    {
        return !value.Contains('\uFFFD', StringComparison.Ordinal)
            && ProjectStatusConversion.PlainText(text: value, name: "a value", problem: out _) is not null;
    }

    // The variables object: update-field's options are JSON (--argjson o); read-items is
    // ({p: $p, legacy: $legacy} + (if $c == "" then {} else {c: $c} end)); every other value is a string (--arg)
    private static JqValue? Variables(string field, string[] names, string[] parts, out string problem)
    {
        if (StringComparer.Ordinal.Equals(x: field, y: "read-items-request"))
        {
            List<JqProperty> properties =
            [
                new(Name: "p", Value: JqValue.FromString(parts[0])),
                new(Name: "legacy", Value: JqValue.FromString(parts[2])),
            ];

            if (parts[1].Length != 0)
            {
                properties.Add(new(Name: "c", Value: JqValue.FromString(parts[1])));
            }

            problem = string.Empty;

            return JqValue.FromObject(properties);
        }

        List<JqProperty> values = [];

        for (int index = 0; index < names.Length; index++)
        {
            JqValue? value =
                StringComparer.Ordinal.Equals(x: field, y: "update-field-request") && index == 1
                    ? BoardWrites.Parse(json: parts[index], problem: out problem)
                    : JqValue.FromString(parts[index]);

            if (value is null)
            {
                problem = "the options are not one JSON text";

                return null;
            }

            values.Add(new(Name: names[index], Value: value));
        }

        problem = string.Empty;

        return JqValue.FromObject(values);
    }
}
