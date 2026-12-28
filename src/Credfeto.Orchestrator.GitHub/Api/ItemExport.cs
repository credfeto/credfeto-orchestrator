using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// The JSON gh pr view and gh issue view printed for --json fields (gh 2.106.1 api/export_pr.go and the structs it
// marshals): each field's GraphQL answer reshaped as gh reshaped it, a GraphQL null where gh's Go string field held
// it printed as "", a null time of a check as Go's zero time, and the fields in name order, as Go prints a map
public static class ItemExport
{
    private const string ZERO_TIME = "0001-01-01T00:00:00Z";

    private static readonly Shaped[] AssigneeSpec =
    [
        new(Output: "id", Source: "id", Form: Form.TEXT),
        new(Output: "login", Source: "login", Form: Form.TEXT),
        new(Output: "name", Source: "name", Form: Form.TEXT),
        new(Output: "databaseId", Source: "databaseId", Form: Form.NUMBER),
    ];

    private static readonly Shaped[] LabelSpec =
    [
        new(Output: "id", Source: "id", Form: Form.TEXT),
        new(Output: "name", Source: "name", Form: Form.TEXT),
        new(Output: "description", Source: "description", Form: Form.TEXT),
        new(Output: "color", Source: "color", Form: Form.TEXT),
    ];

    private static readonly Shaped[] MilestoneSpec =
    [
        new(Output: "number", Source: "number", Form: Form.NUMBER),
        new(Output: "title", Source: "title", Form: Form.TEXT),
        new(Output: "description", Source: "description", Form: Form.TEXT),
        new(Output: "dueOn", Source: "dueOn", Form: Form.AS_IS),
    ];

    private static readonly Shaped[] FileSpec =
    [
        new(Output: "path", Source: "path", Form: Form.TEXT),
        new(Output: "additions", Source: "additions", Form: Form.NUMBER),
        new(Output: "deletions", Source: "deletions", Form: Form.NUMBER),
        new(Output: "changeType", Source: "changeType", Form: Form.TEXT),
    ];

    private static readonly Shaped[] CommitAuthorSpec =
    [
        new(Output: "name", Source: "name", Form: Form.TEXT),
        new(Output: "email", Source: "email", Form: Form.TEXT),
        new(Output: "id", Source: "user.id", Form: Form.TEXT),
        new(Output: "login", Source: "user.login", Form: Form.TEXT),
    ];

    private static readonly Shaped[] CommitSpec =
    [
        new(Output: "oid", Source: "oid", Form: Form.TEXT),
        new(Output: "messageHeadline", Source: "messageHeadline", Form: Form.TEXT),
        new(Output: "messageBody", Source: "messageBody", Form: Form.TEXT),
        new(Output: "committedDate", Source: "committedDate", Form: Form.TIME),
        new(Output: "authoredDate", Source: "authoredDate", Form: Form.TIME),
    ];

    private static readonly Shaped[] CheckRunSpec =
    [
        new(Output: "name", Source: "name", Form: Form.TEXT),
        new(Output: "workflowName", Source: "checkSuite.workflowRun.workflow.name", Form: Form.TEXT),
        new(Output: "status", Source: "status", Form: Form.TEXT),
        new(Output: "conclusion", Source: "conclusion", Form: Form.TEXT),
        new(Output: "startedAt", Source: "startedAt", Form: Form.TIME),
        new(Output: "completedAt", Source: "completedAt", Form: Form.TIME),
        new(Output: "detailsUrl", Source: "detailsUrl", Form: Form.TEXT),
    ];

    private static readonly Shaped[] StatusContextSpec =
    [
        new(Output: "context", Source: "context", Form: Form.TEXT),
        new(Output: "state", Source: "state", Form: Form.TEXT),
        new(Output: "targetUrl", Source: "targetUrl", Form: Form.TEXT),
        new(Output: "startedAt", Source: "createdAt", Form: Form.TIME),
    ];

    private static readonly Shaped[] ClosingIssueSpec =
    [
        new(Output: "id", Source: "id", Form: Form.TEXT),
        new(Output: "number", Source: "number", Form: Form.NUMBER),
        new(Output: "url", Source: "url", Form: Form.TEXT),
    ];

    private static readonly Shaped[] RepositorySpec =
    [
        new(Output: "id", Source: "id", Form: Form.TEXT),
        new(Output: "name", Source: "name", Form: Form.TEXT),
    ];

    private static readonly Shaped[] OwnerSpec =
    [
        new(Output: "id", Source: "owner.id", Form: Form.TEXT),
        new(Output: "login", Source: "owner.login", Form: Form.TEXT),
    ];

    public static JqValue Export(
        JqValue item,
        IReadOnlyList<string> fields,
        IReadOnlyDictionary<string, List<JqValue>> lists
    )
    {
        return Sorted(
            fields.Select(field => new JqProperty(Name: field, Value: Field(item: item, field: field, lists: lists)))
        );
    }

    private static JqValue Field(JqValue item, string field, IReadOnlyDictionary<string, List<JqValue>> lists)
    {
        JqValue value = JqOps.Field(value: item, name: field);

        return field switch
        {
            ItemQuery.COMMENTS => Array(lists[field], Comment),
            ItemQuery.REVIEWS => Array(lists[field], Review),
            ItemQuery.STATUS_CHECK_ROLLUP => Rollup(item: item, contexts: lists[field]),
            ItemQuery.CLOSING_ISSUES => Array(lists[field], ClosingIssue),
            "author" => Author(value),
            "assignees" => Array(Nodes(value), Assignee),
            "labels" => Array(Nodes(value), Label),
            "milestone" => value.Kind == JqKind.NULL ? JqValue.Null : Milestone(value),
            "autoMergeRequest" => value.Kind == JqKind.NULL ? JqValue.Null : AutoMerge(value),
            "reviewRequests" => ReviewRequests(Nodes(value)),
            "files" => Array(Nodes(value), File),
            "commits" => Array(Nodes(value), Commit),
            "reviewDecision" => Text(value),
            _ => value,
        };
    }

    // The list's nodes, none when it is null
    public static IReadOnlyList<JqValue> Nodes(JqValue list)
    {
        return JqOps.Field(value: list, name: "nodes") is { Kind: JqKind.ARRAY } nodes ? nodes.Items : [];
    }

    private static JqValue Array(IReadOnlyList<JqValue> nodes, Func<JqValue, JqValue> shape)
    {
        return JqValue.FromArray([.. nodes.Select(shape)]);
    }

    private static JqValue Comment(JqValue node)
    {
        List<JqProperty> properties =
        [
            Copy(node, "id"),
            new(Name: "author", Value: Login(node)),
            Copy(node, "authorAssociation"),
            Copy(node, "body"),
            Copy(node, "createdAt"),
            Copy(node, "includesCreatedEdit"),
            Copy(node, "isMinimized"),
            new(Name: "minimizedReason", Value: Text(JqOps.Field(value: node, name: "minimizedReason"))),
            new(Name: "reactionGroups", Value: Reactions(node)),
        ];

        if (JqOps.Field(value: node, name: "url") is { Kind: JqKind.TEXT, Text.Length: > 0 } url)
        {
            properties.Add(new(Name: "url", Value: url));
        }

        properties.Add(Copy(node, "viewerDidAuthor"));

        return JqValue.FromObject(properties);
    }

    private static JqValue Review(JqValue node)
    {
        return JqValue.FromObject([
            Copy(node, "id"),
            new(Name: "author", Value: Login(node)),
            Copy(node, "authorAssociation"),
            Copy(node, "body"),
            Copy(node, "submittedAt"),
            new(Name: "includesCreatedEdit", Value: JqValue.False),
            new(Name: "reactionGroups", Value: Reactions(node)),
            Copy(node, "state"),
            new(Name: "commit", Value: Object(new JqProperty(Name: "oid", Value: Text(Path(node, "commit", "oid"))))),
        ]);
    }

    // gh's CommentAuthor: the login alone, "" for a deleted account
    private static JqValue Login(JqValue node)
    {
        return Object(new JqProperty(Name: "login", Value: Text(Path(node, "author", "login"))));
    }

    // gh's Author: an account without an id is an App, its login prefixed with app/
    private static JqValue Author(JqValue author)
    {
        string id = Text(JqOps.Field(value: author, name: "id")).Text;
        string login = Text(JqOps.Field(value: author, name: "login")).Text;

        return id.Length == 0
            ? Sorted([
                new(Name: "is_bot", Value: JqValue.True),
                new(Name: "login", Value: JqValue.FromString("app/" + login)),
            ])
            : Sorted([
                new(Name: "id", Value: JqValue.FromString(id)),
                new(Name: "is_bot", Value: JqValue.False),
                new(Name: "login", Value: JqValue.FromString(login)),
                new(Name: "name", Value: Text(JqOps.Field(value: author, name: "name"))),
            ]);
    }

    private static JqValue Assignee(JqValue node)
    {
        return Shape(node: node, spec: AssigneeSpec);
    }

    private static JqValue Label(JqValue node)
    {
        return Shape(node: node, spec: LabelSpec);
    }

    private static JqValue Milestone(JqValue milestone)
    {
        return Shape(node: milestone, spec: MilestoneSpec);
    }

    private static JqValue AutoMerge(JqValue request)
    {
        return JqValue.FromObject([
            Copy(request, "authorEmail"),
            Copy(request, "commitBody"),
            Copy(request, "commitHeadline"),
            new(Name: "mergeMethod", Value: Text(JqOps.Field(value: request, name: "mergeMethod"))),
            Copy(request, "enabledAt"),
            new(Name: "enabledBy", Value: Author(JqOps.Field(value: request, name: "enabledBy"))),
        ]);
    }

    // Users and teams only, as gh exported them (a Bot reviewer is left out)
    private static JqValue ReviewRequests(IReadOnlyList<JqValue> nodes)
    {
        List<JqValue> requests = [];

        foreach (JqValue reviewer in nodes.Select(node => JqOps.Field(value: node, name: "requestedReviewer")))
        {
            string type = Text(JqOps.Field(value: reviewer, name: "__typename")).Text;
            JqValue typeName = JqValue.FromString(type);

            if (StringComparer.Ordinal.Equals(x: type, y: "User"))
            {
                requests.Add(
                    Sorted([
                        new(Name: "__typename", Value: typeName),
                        new(Name: "login", Value: Text(JqOps.Field(value: reviewer, name: "login"))),
                    ])
                );
            }
            else if (StringComparer.Ordinal.Equals(x: type, y: "Team"))
            {
                string slug =
                    Text(Path(reviewer, "organization", "login")).Text
                    + "/"
                    + Text(JqOps.Field(value: reviewer, name: "slug")).Text;
                requests.Add(
                    Sorted([
                        new(Name: "__typename", Value: typeName),
                        new(Name: "name", Value: Text(JqOps.Field(value: reviewer, name: "name"))),
                        new(Name: "slug", Value: JqValue.FromString(slug)),
                    ])
                );
            }
        }

        return JqValue.FromArray(requests);
    }

    private static JqValue File(JqValue node)
    {
        return Shape(node: node, spec: FileSpec);
    }

    private static JqValue Commit(JqValue node)
    {
        JqValue commit = JqOps.Field(value: node, name: "commit");
        JqValue authors = Array(Nodes(JqOps.Field(value: commit, name: "authors")), static author =>
            Sorted(Properties(node: author, spec: CommitAuthorSpec))
        );

        return Sorted([.. Properties(node: commit, spec: CommitSpec), new(Name: "authors", Value: authors)]);
    }

    // The head commit's checks; null when the pull request has no commit
    private static JqValue Rollup(JqValue item, List<JqValue> contexts)
    {
        return Nodes(JqOps.Field(value: item, name: ItemQuery.STATUS_CHECK_ROLLUP)).Count == 0
            ? JqValue.Null
            : Array(contexts, Check);
    }

    private static JqValue Check(JqValue node)
    {
        JqValue type = JqValue.FromString(Text(JqOps.Field(value: node, name: "__typename")).Text);
        IReadOnlyList<Shaped> spec = StringComparer.Ordinal.Equals(x: type.Text, y: "CheckRun")
            ? CheckRunSpec
            : StatusContextSpec;

        return Sorted([new(Name: "__typename", Value: type), .. Properties(node: node, spec: spec)]);
    }

    private static JqValue ClosingIssue(JqValue node)
    {
        JqValue repository = JqOps.Field(value: node, name: "repository");
        JqValue shapedRepository = Sorted([
            .. Properties(node: repository, spec: RepositorySpec),
            new(Name: "owner", Value: Sorted(Properties(node: repository, spec: OwnerSpec))),
        ]);

        return Sorted([
            .. Properties(node: node, spec: ClosingIssueSpec),
            new(Name: "repository", Value: shapedRepository),
        ]);
    }

    // The fields in the spec's order, each from its source path in the form gh's Go type gave it
    private static JqValue Shape(JqValue node, IReadOnlyList<Shaped> spec)
    {
        return JqValue.FromObject(Properties(node: node, spec: spec));
    }

    private static IReadOnlyList<JqProperty> Properties(JqValue node, IReadOnlyList<Shaped> spec)
    {
        return
        [
            .. spec.Select(field =>
            {
                JqValue value = Path(node, field.Source.Split('.'));

                return new JqProperty(
                    Name: field.Output,
                    Value: field.Form switch
                    {
                        Form.TEXT => Text(value),
                        Form.NUMBER => Number(value),
                        Form.TIME => Time(value),
                        _ => value,
                    }
                );
            }),
        ];
    }

    // gh's ReactionGroups: only the reactions someone gave
    private static JqValue Reactions(JqValue node)
    {
        return JqValue.FromArray([
            .. Iterated(JqOps.Field(value: node, name: "reactionGroups"))
                .Where(static group => Path(group, "users", "totalCount") is { Kind: JqKind.NUMBER, Number: > 0 }),
        ]);
    }

    private static IReadOnlyList<JqValue> Iterated(JqValue value)
    {
        return value.Kind == JqKind.ARRAY ? value.Items : [];
    }

    private static JqProperty Copy(JqValue node, string name)
    {
        return new(Name: name, Value: JqOps.Field(value: node, name: name));
    }

    private static JqValue Path(JqValue value, params IReadOnlyList<string> names)
    {
        return names.Aggregate(seed: value, func: static (current, name) => JqOps.Field(value: current, name: name));
    }

    // A Go string: null (or anything that is not a string) prints as ""
    private static JqValue Text(JqValue value)
    {
        return value.Kind == JqKind.TEXT ? value : JqValue.FromString(string.Empty);
    }

    private static JqValue Number(JqValue value)
    {
        return value.Kind == JqKind.NUMBER ? value : JqValue.FromInteger(0);
    }

    // A Go time.Time: null prints as the zero time
    private static JqValue Time(JqValue value)
    {
        return value.Kind == JqKind.TEXT ? value : JqValue.FromString(ZERO_TIME);
    }

    private static JqValue Object(JqProperty property)
    {
        return JqValue.FromObject([property]);
    }

    private static JqValue Sorted(IEnumerable<JqProperty> properties)
    {
        return JqValue.FromObject([.. properties.OrderBy(static p => p.Name, StringComparer.Ordinal)]);
    }

    // How gh's Go type held a field: a string (null as ""), a number (null as 0), a time (null as the zero time) or
    // the value as GitHub gave it
    private enum Form
    {
        TEXT,
        NUMBER,
        TIME,
        AS_IS,
    }

    // One exported field: its name, the path of the GraphQL field it comes from and its form
    [DebuggerDisplay("{Output}")]
    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Shaped(string Output, string Source, Form Form);
}
