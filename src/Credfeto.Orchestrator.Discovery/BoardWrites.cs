using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The reads around lib/workflow-board's board writes (#252): what the shell gets from the GitHub responses of
// update_workflow_status, fetch_single_item_workflow_status, report_missing_workflow_project and
// _wf_invite_trusted_collaborators. ResponseField and SetupIssueNumber print what gh's own --jq filter prints for the
// response (gh decodes the JSON itself and prints a string as itself, null as an empty line and `// empty` as
// nothing); CollaboratorLookup and CollaboratorInvite print what the shell builds from its jq reads. Each answers only
// for a response whose every value it reads has the shape GitHub gives, so the answer is certain; anything else is
// refused (null with the reason) and the shell reads it its own way. The GitHub calls, and so every board write, stay
// in the shell.
public static class BoardWrites
{
    private const string NEW_LINE = "\n";
    private const char REPLACEMENT_CHARACTER = '�';
    private const char OPEN_BRACE = '{';

    // The trusted login _wf_invite_trusted_collaborators never invites
    private const string COPILOT_REVIEWER = "copilot-pull-request-reviewer";

    // _wf_invite_trusted_collaborators' updateProjectV2Collaborators mutation, as the shell holds it
    private const string INVITE_MUTATION =
        "mutation($p:ID!,$c:[ProjectV2Collaborator!]!)"
        + "{updateProjectV2Collaborators(input:{projectId:$p,collaborators:$c})"
        + "{collaborators(first:5){nodes{...on User{login}}}}}";

    // A whole number this long or shorter is printed by gh as its digits
    private const int MAX_NUMBER_DIGITS = 15;

    private static readonly IReadOnlyDictionary<string, BoardResponseRead> Fields = new Dictionary<
        string,
        BoardResponseRead
    >(StringComparer.Ordinal)
    {
        // update_workflow_status and fetch_single_item_workflow_status: gh api <issue or pull request> --jq '.node_id'
        ["node-id"] = new(Path: ["node_id"], EmptyAlternative: false),

        // gh api graphql (addProjectV2ItemById) --jq '.data.addProjectV2ItemById.item.id'
        ["added-item-id"] = new(Path: ["data", "addProjectV2ItemById", "item", "id"], EmptyAlternative: false),

        // fetch_single_item_workflow_status: gh api graphql (the card's Status) --jq
        // '.data.node.fieldValueByName.optionId // empty'
        ["status-option-id"] = new(Path: ["data", "node", "fieldValueByName", "optionId"], EmptyAlternative: true),
    };

    // The fields ResponseField reads, sorted
    public static IReadOnlyList<string> FieldNames { get; } = [.. Fields.Keys.Order(StringComparer.Ordinal)];

    public static bool IsField(string field)
    {
        return Fields.ContainsKey(field);
    }

    // The named field of the response as gh's --jq prints it: a string as itself and null as an empty line, each
    // ended by a newline, or nothing for a `// empty` filter whose value is null or false
    public static string? ResponseField(string response, string field, out string problem)
    {
        if (!Fields.TryGetValue(key: field, value: out BoardResponseRead? read))
        {
            return Refuse(problem: out problem, reason: "there is no field " + field);
        }

        JqValue? root = Parse(json: response, problem: out problem);

        if (root is null)
        {
            return null;
        }

        JqValue? value = PathValue(root: root, path: read.Path, problem: out problem);

        if (value is null)
        {
            return null;
        }

        return value.Kind switch
        {
            JqKind.NULL => read.EmptyAlternative ? string.Empty : NEW_LINE,
            JqKind.FALSE when read.EmptyAlternative => string.Empty,
            JqKind.TEXT => Line(value: value, name: "the response's " + field, problem: out problem),
            _ => Refuse(problem: out problem, reason: "the response's " + field + " is " + value.TypeName()),
        };
    }

    // report_missing_workflow_project's read of the open issues gh issue list --json number,title gives:
    // map(select(.title==env.WF_TITLE)) | .[0].number // empty, with WF_TITLE the setup issue's title
    public static string? SetupIssueNumber(string issues, string title, out string problem)
    {
        if (!IsPlainArgument(value: title, name: "the title", problem: out problem))
        {
            return null;
        }

        JqValue? root = Parse(json: issues, problem: out problem);

        if (root is null)
        {
            return null;
        }

        if (root.Kind != JqKind.ARRAY)
        {
            return Refuse(problem: out problem, reason: "the issue list is " + root.TypeName() + ", not an array");
        }

        JqValue? first = null;

        foreach (JqValue issue in root.Items)
        {
            if (issue.Kind is not (JqKind.DICTIONARY or JqKind.NULL))
            {
                return Refuse(problem: out problem, reason: "an issue is " + issue.TypeName() + ", not an object");
            }

            JqValue issueTitle = JqOps.Field(value: issue, name: "title");

            if (
                first is null
                && issueTitle.Kind == JqKind.TEXT
                && StringComparer.Ordinal.Equals(x: issueTitle.Text, y: title)
            )
            {
                first = issue;
            }
        }

        return first is null ? string.Empty : IssueNumber(issue: first, problem: out problem);
    }

    // The first half of _wf_invite_trusted_collaborators: the trusted logins (the JSON list get_trusted_logins
    // prints) less the empty ones and the copilot reviewer, as jq -r '.[]' gives them, counted, then the batched
    // user-node lookup query it builds for them: "0" alone when no login is left
    public static string? CollaboratorLookup(string trustedLogins, out string problem)
    {
        JqValue? root = Parse(json: trustedLogins, problem: out problem);

        if (root is null)
        {
            return null;
        }

        if (root.Kind != JqKind.ARRAY)
        {
            return Refuse(problem: out problem, reason: "the trusted logins are " + root.TypeName() + ", not a list");
        }

        List<string> logins = [];

        foreach (JqValue login in root.Items)
        {
            if (login.Kind != JqKind.TEXT)
            {
                return Refuse(problem: out problem, reason: "a trusted login is " + login.TypeName());
            }

            string? text = PlainText(value: login, name: "a trusted login", problem: out problem);

            if (text is null)
            {
                return null;
            }

            if (text.Length != 0 && !StringComparer.Ordinal.Equals(x: text, y: COPILOT_REVIEWER))
            {
                logins.Add(text);
            }
        }

        return LookupAnswer(logins);
    }

    // The second half of _wf_invite_trusted_collaborators: from the user-node lookup's response, the
    // updateProjectV2Collaborators request it sends with gh api graphql --input -, as jq -c builds it, for each of
    // the count logins whose .data.u<n>.id jq -r prints as an id; nothing when none does
    public static string? CollaboratorInvite(string lookup, string projectId, int count, out string problem)
    {
        if (!IsPlainArgument(value: projectId, name: "the project id", problem: out problem))
        {
            return null;
        }

        JqValue? root = Parse(json: lookup, problem: out problem);

        if (root is null)
        {
            return null;
        }

        List<JqValue> collaborators = [];

        for (int index = 0; index < count; index++)
        {
            string? userId = UserId(root: root, index: index, problem: out problem);

            if (problem.Length != 0)
            {
                return null;
            }

            if (userId is not null)
            {
                collaborators.Add(
                    JqValue.FromObject([
                        new(Name: "userId", Value: JqValue.FromString(userId)),
                        new(Name: "role", Value: JqValue.FromString("WRITER")),
                    ])
                );
            }
        }

        problem = string.Empty;

        return collaborators.Count == 0
            ? string.Empty
            : InviteRequest(projectId: projectId, collaborators: collaborators);
    }

    private static string LookupAnswer(IReadOnlyList<string> logins)
    {
        if (logins.Count == 0)
        {
            return "0" + NEW_LINE;
        }

        StringBuilder query = new("query{");

        for (int index = 0; index < logins.Count; index++)
        {
            query
                .Append('u')
                .Append(index.ToString(CultureInfo.InvariantCulture))
                .Append(":user(login:\"")
                .Append(logins[index])
                .Append("\"){id}");
        }

        query.Append('}');

        return logins.Count.ToString(CultureInfo.InvariantCulture) + NEW_LINE + query + NEW_LINE;
    }

    private static string InviteRequest(string projectId, IReadOnlyList<JqValue> collaborators)
    {
        JqValue request = JqValue.FromObject([
            new(Name: "query", Value: JqValue.FromString(INVITE_MUTATION)),
            new(
                Name: "variables",
                Value: JqValue.FromObject([
                    new(Name: "p", Value: JqValue.FromString(projectId)),
                    new(Name: "c", Value: JqValue.FromArray(collaborators)),
                ])
            ),
        ]);

        return JqFormatter.ToJson(request) + NEW_LINE;
    }

    // .data.u<index>.id as jq -r prints it, null for one the shell skips (empty, "null", starting with "{", or jq
    // failing on a value along the path that is not an object), with a problem for a value jq may print otherwise
    private static string? UserId(JqValue root, int index, out string problem)
    {
        JqValue value = root;
        string[] path = ["data", "u" + index.ToString(CultureInfo.InvariantCulture), "id"];

        foreach (string name in path)
        {
            if (value.Kind is not (JqKind.DICTIONARY or JqKind.NULL))
            {
                // jq fails, prints nothing, and the shell skips the login
                problem = string.Empty;

                return null;
            }

            value = JqOps.Field(value: value, name: name);
        }

        switch (value.Kind)
        {
            case JqKind.NULL:
            case JqKind.DICTIONARY:
                // jq -r prints null or an object's JSON, which the shell skips
                problem = string.Empty;

                return null;
            case JqKind.TEXT:
                string? text = PlainText(value: value, name: "a user id", problem: out problem);

                return IsSkippedUserId(text) ? null : text;
            default:
                return Refuse(problem: out problem, reason: "a user id is " + value.TypeName());
        }
    }

    // The shell skips an id jq -r prints empty, as null or as an object
    private static bool IsSkippedUserId(string? text)
    {
        return text is null
            || text.Length == 0
            || StringComparer.Ordinal.Equals(x: text, y: "null")
            || text[0] == OPEN_BRACE;
    }

    // .number // empty of the first matching issue: its digits on a line, or nothing for null or false
    private static string? IssueNumber(JqValue issue, out string problem)
    {
        JqValue number = JqOps.Field(value: issue, name: "number");

        if (number.Kind is JqKind.NULL or JqKind.FALSE)
        {
            problem = string.Empty;

            return string.Empty;
        }

        if (
            number.Kind == JqKind.NUMBER
            && number.Text.Length is > 0 and <= MAX_NUMBER_DIGITS
            && number.Text.All(char.IsAsciiDigit)
            && (number.Text[0] != '0' || number.Text.Length == 1)
        )
        {
            problem = string.Empty;

            return number.Text + NEW_LINE;
        }

        return Refuse(
            problem: out problem,
            reason: "the setup issue's number is " + number.TypeName() + ", not a whole number"
        );
    }

    // The value at path, reading through objects and nulls as gh's jq does; null with a problem for a value along the
    // path that is neither, where gh's jq fails
    private static JqValue? PathValue(JqValue root, IReadOnlyList<string> path, out string problem)
    {
        JqValue value = root;

        foreach (string name in path)
        {
            if (value.Kind is not (JqKind.DICTIONARY or JqKind.NULL))
            {
                return RefuseValue(
                    problem: out problem,
                    reason: "a value on the path to " + name + " is " + value.TypeName() + ", not an object"
                );
            }

            value = JqOps.Field(value: value, name: name);
        }

        problem = string.Empty;

        return value;
    }

    private static string? Line(JqValue value, string name, out string problem)
    {
        string? text = PlainText(value: value, name: name, problem: out problem);

        return text is null ? null : text + NEW_LINE;
    }

    // One JSON text, free of U+FFFD (which may stand for bytes that are not UTF-8) both as read and as its escapes
    // decode (a lone surrogate)
    internal static JqValue? Parse(string json, out string problem)
    {
        if (json.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            return RefuseValue(
                problem: out problem,
                reason: "the response holds U+FFFD, which may stand for bytes that are not UTF-8"
            );
        }

        try
        {
            JqValue value = JqParser.Parse(json);

            if (
                JqFormatter
                    .ToJson(value)
                    .Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal)
            )
            {
                return RefuseValue(
                    problem: out problem,
                    reason: "the response holds U+FFFD from an escape or a lone surrogate"
                );
            }

            problem = string.Empty;

            return value;
        }
        catch (JqException exception)
        {
            return RefuseValue(problem: out problem, reason: "the response is not one JSON text: " + exception.Message);
        }
    }

    // A string printed as one line: no control character and no lone surrogate
    private static string? PlainText(JqValue value, string name, out string problem)
    {
        string text = value.Text;

        if (text.Any(char.IsControl) || !WorkItemFields.IsWellFormed(text))
        {
            return Refuse(problem: out problem, reason: name + " holds a control character or a lone surrogate");
        }

        problem = string.Empty;

        return text;
    }

    private static bool IsPlainArgument(string value, string name, out string problem)
    {
        if (
            value.Length == 0
            || value.Any(char.IsControl)
            || value.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal)
            || !WorkItemFields.IsWellFormed(value)
        )
        {
            problem = name + " is empty or not plain text";

            return false;
        }

        problem = string.Empty;

        return true;
    }

    private static string? Refuse(out string problem, string reason)
    {
        problem = reason;

        return null;
    }

    private static JqValue? RefuseValue(out string problem, string reason)
    {
        problem = reason;

        return null;
    }
}
