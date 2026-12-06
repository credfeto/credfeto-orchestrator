using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The Workflow board reads of lib/workflow-board (#252): what the shell's jq programs print for one GraphQL response.
// ApprovedItems and ItemStatuses read one page of the board's items listing (fetch_board_approved_items and
// fetch_board_item_statuses), ItemCard one item's own project cards (_wf_lookup_item_on_board). Each answers only for
// a response whose every value it reads has the shape GitHub gives, so jq's answer is certain; anything else is
// refused (null with the reason) and the shell reads it with jq. The plan-approval gate reads ApprovedItems' keys, so
// a refusal is always preferred to a guess.
public static class BoardPages
{
    private const char NEW_LINE = '\n';
    private const char TAB = '\t';
    private const char REPLACEMENT_CHARACTER = '�';
    private const string PRESENT = "present";
    private const string ABSENT = "absent";
    private const string UNKNOWN = "unknown";

    // .data.repository.issueOrPullRequest.projectItems, where _wf_lookup_item_on_board's query puts the item's cards
    private static readonly string[] CardPath = ["data", "repository", "issueOrPullRequest", "projectItems"];

    // The page's items, where the board listing's query puts them
    private static readonly string[] ItemsPath = ["data", "node", "items"];

    private static readonly string[] PageInfoPath = ["pageInfo"];

    private static readonly string[] FieldValuesPath = ["fieldValues"];

    private static readonly string[] RepositoryPath = ["repository"];

    // A whole number this long or shorter is printed by every jq version as its digits
    private const int MAX_NUMBER_DIGITS = 15;

    // The page as board_approved_page prints it: the pagination lines, then
    // .data.node.items.nodes[] | select((.content | type) == "object") | select(.content.number? != null)
    // | select(.fieldValues.nodes | map(.optionId? // "") | any(. == $opt))
    // | "\(.content.repository.nameWithOwner)/\(.content.number)"
    public static string? ApprovedItems(string page, string optionId, out string problem)
    {
        if (!IsPlainArgument(value: optionId, name: "the option id", problem: out problem))
        {
            return null;
        }

        IReadOnlyList<JqValue>? nodes = PageNodes(page: page, pagination: out string pagination, problem: out problem);

        if (nodes is null)
        {
            return null;
        }

        StringBuilder builder = new(pagination);

        foreach (JqValue node in nodes)
        {
            if (!ApprovedLine(node: node, optionId: optionId, builder: builder, problem: out problem))
            {
                return null;
            }
        }

        problem = string.Empty;

        return builder.ToString();
    }

    // The page as board_item_statuses_page prints it: the pagination lines, "empty" or "listed", then
    // .data.node.items.nodes[] | select((.content | type) == "object") | select(.content.number? != null) | . as $item
    // | ($item.fieldValues.nodes[] | select(.field.name? == "Status") | .optionId) as $opt
    // | "\($item.content.repository.nameWithOwner)/\($item.content.number)\t\($opt)"
    public static string? ItemStatuses(string page, out string problem)
    {
        IReadOnlyList<JqValue>? nodes = PageNodes(page: page, pagination: out string pagination, problem: out problem);

        if (nodes is null)
        {
            return null;
        }

        StringBuilder builder = new(pagination);
        builder.Append(nodes.Count == 0 ? "empty" : "listed").Append(NEW_LINE);

        foreach (JqValue node in nodes)
        {
            if (!StatusLines(node: node, builder: builder, problem: out problem))
            {
                return null;
            }
        }

        problem = string.Empty;

        return builder.ToString();
    }

    // The card as _wf_read_item_card reads it: the presence, from
    // (.data.repository.issueOrPullRequest.projectItems.nodes? // null) as $nodes | if $nodes == null then "unknown"
    // elif any($nodes[]; .project.id? == $p) then "present" else "absent" end
    // then, for a card that is present, [.data.repository.issueOrPullRequest.projectItems.nodes[]
    // | select(.project.id? == $p) | .fieldValueByName.optionId? // empty][0] // empty, one a line
    public static string? ItemCard(string response, string projectId, out string problem)
    {
        if (!IsPlainArgument(value: projectId, name: "the project id", problem: out problem))
        {
            return null;
        }

        JqValue? root = Parse(json: response, problem: out problem);

        if (root is null)
        {
            return null;
        }

        IReadOnlyList<JqValue>? nodes = CardNodes(root: root, known: out bool known, problem: out problem);

        if (!known)
        {
            // A null along the path: jq's $nodes is null
            return problem.Length == 0 ? UNKNOWN + NEW_LINE + NEW_LINE : null;
        }

        return CardAnswer(nodes: nodes ?? [], projectId: projectId, problem: out problem);
    }

    private static string? CardAnswer(IReadOnlyList<JqValue> nodes, string projectId, out string problem)
    {
        bool present = false;
        string? optionId = null;

        foreach (JqValue node in nodes)
        {
            bool? matches = CardMatches(node: node, projectId: projectId, problem: out problem);

            if (matches is null)
            {
                return null;
            }

            if (matches.Value)
            {
                present = true;

                // Every matching card is read, as jq builds the whole list before taking its first entry
                string? candidate = CardOptionId(node: node, problem: out problem);

                if (problem.Length != 0)
                {
                    return null;
                }

                optionId ??= candidate;
            }
        }

        problem = string.Empty;

        return present ? PRESENT + NEW_LINE + (optionId ?? string.Empty) + NEW_LINE : ABSENT + NEW_LINE + NEW_LINE;
    }

    // The path to the item's cards: null with known false and no problem when jq's path reads null (unknown); null
    // with a problem for a value along it that is not an object, or cards that are not a list
    private static IReadOnlyList<JqValue>? CardNodes(JqValue root, out bool known, out string problem)
    {
        known = false;

        if (root.Kind != JqKind.DICTIONARY)
        {
            problem = "the response is " + root.TypeName() + ", not an object";

            return null;
        }

        JqValue value = root;

        foreach (string name in CardPath)
        {
            value = JqOps.Field(value: value, name: name);

            if (value.Kind == JqKind.NULL)
            {
                problem = string.Empty;

                return null;
            }

            if (value.Kind != JqKind.DICTIONARY)
            {
                problem = "the response's " + name + " is " + value.TypeName() + ", not an object";

                return null;
            }
        }

        JqValue nodes = JqOps.Field(value: value, name: "nodes");

        if (nodes.Kind == JqKind.NULL)
        {
            problem = string.Empty;

            return null;
        }

        if (nodes.Kind != JqKind.ARRAY)
        {
            problem = "the item's project cards are " + nodes.TypeName() + ", not an array";

            return null;
        }

        known = true;
        problem = string.Empty;

        return nodes.Items;
    }

    // Whether the card is on the board: .project.id? == $p, for a card that is an object whose project is an object or
    // null and whose project id is a string or null
    private static bool? CardMatches(JqValue node, string projectId, out string problem)
    {
        if (node.Kind != JqKind.DICTIONARY)
        {
            problem = "a project card is " + node.TypeName() + ", not an object";

            return null;
        }

        JqValue? project = ObjectOrNull(
            value: JqOps.Field(value: node, name: "project"),
            name: "a project card's project",
            problem: out problem
        );

        if (project is null)
        {
            return null;
        }

        JqValue id = JqOps.Field(value: project, name: "id");

        if (id.Kind is not (JqKind.TEXT or JqKind.NULL))
        {
            problem = "a project card's project id is " + id.TypeName() + ", not a string";

            return null;
        }

        return id.Kind == JqKind.TEXT && StringComparer.Ordinal.Equals(x: id.Text, y: projectId);
    }

    // .fieldValueByName.optionId? // empty: null for no option id, with a problem for a shape jq may read otherwise
    private static string? CardOptionId(JqValue node, out string problem)
    {
        JqValue? value = ObjectOrNull(
            value: JqOps.Field(value: node, name: "fieldValueByName"),
            name: "a project card's Status value",
            problem: out problem
        );

        if (value is null)
        {
            return null;
        }

        JqValue optionId = JqOps.Field(value: value, name: "optionId");

        if (optionId.Kind is JqKind.NULL or JqKind.FALSE)
        {
            problem = string.Empty;

            return null;
        }

        return optionId.Kind == JqKind.TEXT
            ? PlainText(value: optionId, name: "a project card's option id", problem: out problem)
            : Refuse(problem: out problem, reason: "a project card's option id is " + optionId.TypeName());
    }

    // One page's item list, with the pagination lines (pagination) as board_approved_page prints them, or null with
    // the reason for a page that is not one object holding .data.node.items.nodes as an array and a pageInfo whose
    // hasNextPage is true or false and whose endCursor is a plain string or null
    private static IReadOnlyList<JqValue>? PageNodes(string page, out string pagination, out string problem)
    {
        pagination = string.Empty;
        JqValue? root = Parse(json: page, problem: out problem);

        if (root is null)
        {
            return null;
        }

        JqValue? items = Path(root: root, names: ItemsPath, problem: out problem);

        if (items is null)
        {
            return null;
        }

        JqValue nodes = JqOps.Field(value: items, name: "nodes");

        if (nodes.Kind != JqKind.ARRAY)
        {
            problem = "the page's item list is " + nodes.TypeName() + ", not an array";

            return null;
        }

        string? lines = Pagination(items: items, problem: out problem);

        if (lines is null)
        {
            return null;
        }

        pagination = lines;

        return nodes.Items;
    }

    // (.hasNextPage // "false"), (.endCursor // "") as jq -r prints them, then `head -1` and `tail -1` of that once
    // $(...) has dropped its trailing newlines: an empty cursor leaves hasNextPage as the last line, so the cursor
    // line is then hasNextPage too
    private static string? Pagination(JqValue items, out string problem)
    {
        JqValue? pageInfo = Path(root: items, names: PageInfoPath, problem: out problem);

        if (pageInfo is null)
        {
            return null;
        }

        JqValue hasNextPage = JqOps.Field(value: pageInfo, name: "hasNextPage");

        if (hasNextPage.Kind is not (JqKind.TRUE or JqKind.FALSE))
        {
            return Refuse(problem: out problem, reason: "the page's hasNextPage is " + hasNextPage.TypeName());
        }

        JqValue endCursor = JqOps.Field(value: pageInfo, name: "endCursor");
        string? cursor = endCursor.Kind switch
        {
            JqKind.NULL => string.Empty,
            JqKind.TEXT => PlainText(value: endCursor, name: "the page's endCursor", problem: out problem),
            _ => Refuse(problem: out problem, reason: "the page's endCursor is " + endCursor.TypeName()),
        };

        if (cursor is null)
        {
            return null;
        }

        string head = hasNextPage.Kind == JqKind.TRUE ? "true" : "false";
        string tail = cursor.Length == 0 ? head : cursor;
        problem = string.Empty;

        return head + NEW_LINE + tail + NEW_LINE;
    }

    // One node's approved line, if any, appended to builder: false with the reason for a shape jq may read otherwise
    private static bool ApprovedLine(JqValue node, string optionId, StringBuilder builder, out string problem)
    {
        string? number = ItemNumber(node: node, problem: out problem);

        if (number is null)
        {
            return problem.Length == 0;
        }

        IReadOnlyList<JqValue>? values = FieldValues(node: node, problem: out problem);

        if (values is null)
        {
            return false;
        }

        // map(.optionId? // "") | any(. == $opt): a value that is not an object gives "", which never matches
        bool approved = values.Any(value =>
            value.Kind == JqKind.DICTIONARY
            && JqOps.Field(value: value, name: "optionId") is { Kind: JqKind.TEXT } id
            && StringComparer.Ordinal.Equals(x: id.Text, y: optionId)
        );

        if (!approved)
        {
            return true;
        }

        string? key = ItemKey(node: node, number: number, problem: out problem);

        if (key is null)
        {
            return false;
        }

        builder.Append(key).Append(NEW_LINE);

        return true;
    }

    // One node's Status lines appended to builder: false with the reason for a shape jq may read otherwise
    private static bool StatusLines(JqValue node, StringBuilder builder, out string problem)
    {
        string? number = ItemNumber(node: node, problem: out problem);

        if (number is null)
        {
            return problem.Length == 0;
        }

        IReadOnlyList<JqValue>? values = FieldValues(node: node, problem: out problem);

        if (values is null)
        {
            return false;
        }

        List<string> optionIds = [];

        foreach (JqValue value in values)
        {
            string? optionId = StatusOptionId(value: value, problem: out problem);

            if (problem.Length != 0)
            {
                return false;
            }

            if (optionId is not null)
            {
                optionIds.Add(optionId);
            }
        }

        if (optionIds.Count == 0)
        {
            return true;
        }

        string? key = ItemKey(node: node, number: number, problem: out problem);

        if (key is null)
        {
            return false;
        }

        foreach (string optionId in optionIds)
        {
            builder.Append(key).Append(TAB).Append(optionId).Append(NEW_LINE);
        }

        return true;
    }

    // select(.field.name? == "Status") | .optionId: null for a value of another field, with a problem for a shape jq
    // may read otherwise (a value or field that is not an object or null, an option id that is not a plain string)
    private static string? StatusOptionId(JqValue value, out string problem)
    {
        if (value.Kind != JqKind.DICTIONARY)
        {
            return Refuse(problem: out problem, reason: "a field value is " + value.TypeName() + ", not an object");
        }

        JqValue? field = ObjectOrNull(
            value: JqOps.Field(value: value, name: "field"),
            name: "a field value's field",
            problem: out problem
        );

        if (field is null)
        {
            return null;
        }

        JqValue name = JqOps.Field(value: field, name: "name");

        if (name.Kind != JqKind.TEXT || !StringComparer.Ordinal.Equals(x: name.Text, y: "Status"))
        {
            return null;
        }

        JqValue optionId = JqOps.Field(value: value, name: "optionId");

        return optionId.Kind == JqKind.TEXT
            ? PlainText(value: optionId, name: "a Status option id", problem: out problem)
            : Refuse(problem: out problem, reason: "a Status option id is " + optionId.TypeName());
    }

    // The item's number when its content is an object with a non-null number, as the selects keep it; null with no
    // problem for an item they skip, and with a problem for a node that is not an object or a number that is not
    // a plain whole number
    private static string? ItemNumber(JqValue node, out string problem)
    {
        if (node.Kind != JqKind.DICTIONARY)
        {
            return Refuse(problem: out problem, reason: "an item is " + node.TypeName() + ", not an object");
        }

        JqValue content = JqOps.Field(value: node, name: "content");

        if (content.Kind != JqKind.DICTIONARY)
        {
            problem = string.Empty;

            return null;
        }

        JqValue number = JqOps.Field(value: content, name: "number");

        if (number.Kind == JqKind.NULL)
        {
            problem = string.Empty;

            return null;
        }

        if (
            number.Kind == JqKind.NUMBER
            && number.Text.Length is > 0 and <= MAX_NUMBER_DIGITS
            && number.Text.All(char.IsAsciiDigit)
            && number.Text[0] != '0'
        )
        {
            problem = string.Empty;

            return number.Text;
        }

        return Refuse(
            problem: out problem,
            reason: "an item's number is " + number.TypeName() + ", not a whole number"
        );
    }

    // .fieldValues.nodes, which jq iterates: null with the reason unless it is an array
    private static IReadOnlyList<JqValue>? FieldValues(JqValue node, out string problem)
    {
        JqValue? fieldValues = Path(root: node, names: FieldValuesPath, problem: out problem);

        if (fieldValues is null)
        {
            return null;
        }

        JqValue values = JqOps.Field(value: fieldValues, name: "nodes");

        if (values.Kind != JqKind.ARRAY)
        {
            problem = "an item's field values are " + values.TypeName() + ", not an array";

            return null;
        }

        return values.Items;
    }

    // "\(.content.repository.nameWithOwner)/\(.content.number)" for a repository that is an object with a plain name
    private static string? ItemKey(JqValue node, string number, out string problem)
    {
        JqValue? repository = Path(
            root: JqOps.Field(value: node, name: "content"),
            names: RepositoryPath,
            problem: out problem
        );

        if (repository is null)
        {
            return null;
        }

        JqValue name = JqOps.Field(value: repository, name: "nameWithOwner");

        if (name.Kind != JqKind.TEXT)
        {
            return Refuse(problem: out problem, reason: "an item's repository name is " + name.TypeName());
        }

        string? text = PlainText(value: name, name: "an item's repository name", problem: out problem);

        return text is null ? null : text + "/" + number;
    }

    // Each named field in turn, every one an object
    private static JqValue? Path(JqValue root, IReadOnlyList<string> names, out string problem)
    {
        JqValue value = root;

        if (value.Kind != JqKind.DICTIONARY)
        {
            problem = "the response is " + value.TypeName() + ", not an object";

            return null;
        }

        foreach (string name in names)
        {
            value = JqOps.Field(value: value, name: name);

            if (value.Kind != JqKind.DICTIONARY)
            {
                problem = "the response's " + name + " is " + value.TypeName() + ", not an object";

                return null;
            }
        }

        problem = string.Empty;

        return value;
    }

    // An object, or JqValue.Null for null; null with a problem for anything else
    private static JqValue? ObjectOrNull(JqValue value, string name, out string problem)
    {
        if (value.Kind is JqKind.DICTIONARY or JqKind.NULL)
        {
            problem = string.Empty;

            return value;
        }

        problem = name + " is " + value.TypeName() + ", not an object";

        return null;
    }

    // One JSON text, free of U+FFFD (which may stand for bytes that are not UTF-8) both as read and as jq would see its
    // escapes (a lone surrogate)
    private static JqValue? Parse(string json, out string problem)
    {
        if (json.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem = "the response holds U+FFFD, which may stand for bytes that are not UTF-8";

            return null;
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
                problem =
                    "the response holds U+FFFD from an escape or a lone surrogate, which jq versions read differently";

                return null;
            }

            problem = string.Empty;

            return value;
        }
        catch (JqException exception)
        {
            problem = "the response is not one JSON text: " + exception.Message;

            return null;
        }
    }

    // A string printed as one field of one line: no control character (a tab or newline would split it, a NUL is
    // dropped by the shell) and no lone surrogate
    private static string? PlainText(JqValue value, string name, out string problem)
    {
        string text = value.Text;

        if (text.Any(char.IsControl) || !WorkItemFields.IsWellFormed(text))
        {
            problem = name + " holds a control character or a lone surrogate";

            return null;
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
}
