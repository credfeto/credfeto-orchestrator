using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh pr view and gh issue view --json: whether the labels hold one name through the cfwf MCP server's issue_view;
// every other read through its pr_export_fields and issue_export_fields, which give the fields in GitHub's export
// shapes, as gh printed them (slice 139 of 140 of #252: the GraphQL query the tool sent itself is gone). The server
// reads every list to the end; gh read the comments, reviews, checks and closing issues to the end too, but only the
// first page of 100 of the others, so those are cut to their first 100 as gh printed them
public sealed partial class GitHubApiCommandRunner
{
    private static readonly string[] PullRequestFields =
    [
        "assignees",
        "author",
        "autoMergeRequest",
        "baseRefName",
        "body",
        "closingIssuesReferences",
        "comments",
        "commits",
        "files",
        "headRefName",
        "headRefOid",
        "isCrossRepository",
        "isDraft",
        "labels",
        "mergeStateStatus",
        "mergeable",
        "milestone",
        "number",
        "reviewDecision",
        "reviewRequests",
        "reviews",
        "state",
        "statusCheckRollup",
        "title",
        "url",
    ];

    // The lists gh read only the first page of
    private const int GH_PAGE = 100;

    private static readonly string[] FirstPageLists = ["assignees", "commits", "files", "labels", "reviewRequests"];

    private static readonly string[] IssueFields =
    [
        "assignees",
        "author",
        "body",
        "comments",
        "labels",
        "milestone",
        "number",
        "state",
        "title",
        "url",
    ];

    private async ValueTask<GitHubApiAnswer> ViewAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        IReadOnlyList<string>? fields = ExportFields(fields: command.Fields, pullRequest: command.PullRequest);

        if (fields is null)
        {
            return new(Status: USAGE, Output: ReadOnlyMemory<byte>.Empty, Error: "github-api: unknown --json field");
        }

        JqValue item =
            fields is ["labels"] && command.Jq.Length > 0
                ? await this.LabelNamesAsync(command: command, cancellationToken: cancellationToken)
                : await this.ExportAsync(command: command, fields: fields, cancellationToken: cancellationToken);

        return Answered(value: item, jq: command.Jq);
    }

    // The --json fields as gh splits them, or null when one is not a field the server exports for the item kind
    private static IReadOnlyList<string>? ExportFields(string fields, bool pullRequest)
    {
        string[] names = fields.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string[] known = pullRequest ? PullRequestFields : IssueFields;

        return names.Length > 0 && names.All(name => known.Contains(value: name, comparer: StringComparer.Ordinal))
            ? [.. names.Distinct(StringComparer.Ordinal)]
            : null;
    }

    // {"labels":[{"name":...}...]}, the names the cfwf MCP server's issue_view gives
    private async ValueTask<JqValue> LabelNamesAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        JqValue viewed = await this.McpAsync(
            tool: "issue_view",
            arguments: new(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(command.Repository),
                ["issue"] = McpArgument.Of(Number(command.Number)),
            },
            cancellationToken: cancellationToken
        );
        JqValue labels = JqOps.Field(value: viewed, name: "labels") is { Kind: JqKind.ARRAY } list
            ? JqValue.FromArray([
                .. list.Items.Select(static name => JqValue.FromObject([new(Name: "name", Value: name)])),
            ])
            : throw new GitHubApiException("the cfwf MCP server's issue_view gave no labels");

        return JqValue.FromObject([new(Name: "labels", Value: labels)]);
    }

    // The item's fields as the server exports them: an object holding every field asked for
    private async ValueTask<JqValue> ExportAsync(
        GitHubApiCommand command,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        _ = Split(command.Repository);
        string tool = command.PullRequest ? "pr_export_fields" : "issue_export_fields";
        Dictionary<string, JsonElement> arguments = ItemArguments(command);
        arguments["fields"] = McpArgument.Of(fields);
        JqValue exported = await this.McpAsync(tool: tool, arguments: arguments, cancellationToken: cancellationToken);

        return exported.Kind == JqKind.DICTIONARY && fields.All(field => HasField(value: exported, name: field))
            ? JqValue.FromObject([.. exported.Properties.Select(FirstPage)])
            : throw new GitHubApiException("the cfwf MCP server's export did not give every field asked for");
    }

    private static JqProperty FirstPage(JqProperty property)
    {
        return
            property.Value is { Kind: JqKind.ARRAY, Items.Count: > GH_PAGE }
            && FirstPageLists.Contains(value: property.Name, comparer: StringComparer.Ordinal)
            ? new(Name: property.Name, Value: JqValue.FromArray([.. property.Value.Items.Take(GH_PAGE)]))
            : property;
    }

    private static bool HasField(JqValue value, string name)
    {
        return value.Properties.Any(property => StringComparer.Ordinal.Equals(x: property.Name, y: name));
    }
}
