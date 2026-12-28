using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.GitHub.Api;

// The GraphQL gh pr view and gh issue view sent for --json fields (gh 2.106.1 api/query_builder.go), for the fields
// oneshot asked for: the selections, and the follow-up page queries for the lists gh read to the end (comments,
// reviews, the head commit's checks and the closing issues)
public static class ItemQuery
{
    public const string COMMENTS = "comments";
    public const string REVIEWS = "reviews";
    public const string STATUS_CHECK_ROLLUP = "statusCheckRollup";
    public const string CLOSING_ISSUES = "closingIssuesReferences";

    private const string COMMENT_NODES =
        "nodes{id,author{login,...on User{id,name}},authorAssociation,body,createdAt,includesCreatedEdit,isMinimized,"
        + "minimizedReason,reactionGroups{content,users{totalCount}},url,viewerDidAuthor},"
        + "pageInfo{hasNextPage,endCursor},totalCount";

    private const string REVIEW_NODES =
        "nodes{id,author{login},authorAssociation,submittedAt,body,state,commit{oid},"
        + "reactionGroups{content,users{totalCount}}}pageInfo{hasNextPage,endCursor}totalCount";

    private const string CHECK_NODES =
        "nodes{__typename ...on StatusContext{context,state,targetUrl,createdAt,description},"
        + "...on CheckRun{name,checkSuite{workflowRun{workflow{name}}},status,conclusion,startedAt,completedAt,"
        + "detailsUrl}},pageInfo{hasNextPage,endCursor}";

    private const string CLOSING_ISSUE_NODES =
        "nodes{id,number,url,repository{id,name,owner{id,login}}}pageInfo{hasNextPage,endCursor}";

    private static readonly IReadOnlyDictionary<string, string> Selections = new Dictionary<string, string>(
        StringComparer.Ordinal
    )
    {
        ["author"] = "author{login,...on User{id,name}}",
        ["assignees"] = "assignees(first:100){nodes{id,login,name,databaseId},totalCount}",
        ["labels"] = "labels(first:100){nodes{id,name,description,color},totalCount}",
        ["milestone"] = "milestone{number,title,description,dueOn}",
        ["autoMergeRequest"] =
            "autoMergeRequest{authorEmail,commitBody,commitHeadline,mergeMethod,enabledAt,"
            + "enabledBy{login,...on User{id,name}}}",
        [COMMENTS] = "comments(first: 100){" + COMMENT_NODES + "}",
        ["reviewRequests"] =
            "reviewRequests(first: 100){nodes{requestedReviewer{__typename,...on User{login,name},...on Bot{login},"
            + "...on Team{organization{login}name,slug}}}}",
        [REVIEWS] = "reviews(first: 100){" + REVIEW_NODES + "}",
        ["files"] = "files(first: 100){nodes{additions,deletions,path,changeType}}",
        ["commits"] =
            "commits(first: 100){nodes{commit{authors(first:100){nodes{name,email,user{id,login}}},messageHeadline,"
            + "messageBody,oid,committedDate,authoredDate}}}",
        [STATUS_CHECK_ROLLUP] = RollupSelection(string.Empty),
        [CLOSING_ISSUES] = "closingIssuesReferences(first: 100){" + CLOSING_ISSUE_NODES + "}",
    };

    // The scalar fields oneshot reads, which gh selects by name
    private static readonly string[] Scalars =
    [
        "baseRefName",
        "body",
        "headRefName",
        "headRefOid",
        "isCrossRepository",
        "isDraft",
        "mergeStateStatus",
        "mergeable",
        "number",
        "reviewDecision",
        "state",
        "title",
        "url",
    ];

    private static readonly string[] IssueFields =
    [
        "assignees",
        "author",
        "body",
        COMMENTS,
        "labels",
        "milestone",
        "number",
        "state",
        "title",
        "url",
    ];

    // The --json fields as gh splits them, or null when one is not a field this tool reads for the item kind
    public static IReadOnlyList<string>? Fields(string fields, bool pullRequest)
    {
        string[] names = fields.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        bool known =
            names.Length > 0
            && names.All(name =>
                pullRequest
                    ? Selections.ContainsKey(name) || Scalars.Contains(value: name, comparer: StringComparer.Ordinal)
                    : IssueFields.Contains(value: name, comparer: StringComparer.Ordinal)
            );

        return known ? [.. names.Distinct(StringComparer.Ordinal)] : null;
    }

    public static string Item(IReadOnlyList<string> fields, bool pullRequest)
    {
        string selection = string.Join(
            separator: ',',
            values: fields.Select(field => Selections.TryGetValue(key: field, value: out string? s) ? s : field)
        );

        return "query($owner:String!,$repo:String!,$number:Int!){repository(owner:$owner,name:$repo){"
            + Kind(pullRequest)
            + "(number:$number){"
            + selection
            + "}}}";
    }

    // The query for the page of a list after the cursor
    public static string Page(string field, bool pullRequest)
    {
        string list = field switch
        {
            COMMENTS => "comments(first:100,after:$after){" + COMMENT_NODES + "}",
            REVIEWS => "reviews(first:100,after:$after){" + REVIEW_NODES + "}",
            STATUS_CHECK_ROLLUP => RollupSelection(",after:$after"),
            _ => "closingIssuesReferences(first:100,after:$after){" + CLOSING_ISSUE_NODES + "}",
        };

        return "query($owner:String!,$repo:String!,$number:Int!,$after:String!){repository(owner:$owner,name:$repo){"
            + Kind(pullRequest)
            + "(number:$number){"
            + list
            + "}}}";
    }

    private static string Kind(bool pullRequest)
    {
        return pullRequest ? "pullRequest" : "issue";
    }

    private static string RollupSelection(string after)
    {
        return "statusCheckRollup:commits(last:1){nodes{commit{statusCheckRollup{contexts(first:100"
            + after
            + "){"
            + CHECK_NODES
            + "}}}}}";
    }
}
