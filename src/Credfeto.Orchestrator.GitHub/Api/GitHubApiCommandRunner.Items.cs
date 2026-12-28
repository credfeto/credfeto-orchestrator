using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh pr view and gh issue view --json: whether the labels hold one name through the cfwf MCP server's issue_view;
// every other read through the GraphQL gh sent (the cfwf MCP server's pr_view and issue_view give neither gh's shape
// nor every comment), its lists read to the end as gh read them
public sealed partial class GitHubApiCommandRunner
{
    private const int MAX_PAGES = 100;

    private static readonly string[] PagedLists =
    [
        ItemQuery.COMMENTS,
        ItemQuery.REVIEWS,
        ItemQuery.STATUS_CHECK_ROLLUP,
        ItemQuery.CLOSING_ISSUES,
    ];

    private async ValueTask<GitHubApiAnswer> ViewAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        IReadOnlyList<string>? fields = ItemQuery.Fields(fields: command.Fields, pullRequest: command.PullRequest);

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

    private async ValueTask<JqValue> ExportAsync(
        GitHubApiCommand command,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        (string owner, string name) = Split(command.Repository);
        int number = Number(command.Number);
        string kind = command.PullRequest ? "pullRequest" : "issue";
        JqValue data = await this.QueryAsync(
            body: GraphQlBody.Of(
                query: ItemQuery.Item(fields: fields, pullRequest: command.PullRequest),
                strings: [("owner", owner), ("repo", name)],
                number: number
            ),
            cancellationToken: cancellationToken
        );
        JqValue item = JqOps.Field(value: JqOps.Field(value: data, name: "repository"), name: kind);

        if (item.Kind != JqKind.DICTIONARY)
        {
            throw new GitHubApiException($"GraphQL: Could not resolve to an item with the number of {number}.");
        }

        Dictionary<string, List<JqValue>> lists = [with(StringComparer.Ordinal)];

        foreach (
            string field in PagedLists.Where(list => fields.Contains(value: list, comparer: StringComparer.Ordinal))
        )
        {
            lists[field] = await this.WholeListAsync(
                page: new(
                    Owner: owner,
                    Name: name,
                    Number: number,
                    Kind: kind,
                    Field: field,
                    PullRequest: command.PullRequest
                ),
                first: item,
                cancellationToken: cancellationToken
            );
        }

        return ItemExport.Export(item: item, fields: fields, lists: lists);
    }

    // The list's nodes on the first answer, then on each page after it while GitHub says there is another
    private async ValueTask<List<JqValue>> WholeListAsync(
        ListPage page,
        JqValue first,
        CancellationToken cancellationToken
    )
    {
        JqValue list = List(item: first, field: page.Field);
        List<JqValue> nodes = [.. ItemExport.Nodes(list)];

        int pages = 1;

        while (NextCursor(list) is { } cursor)
        {
            if (++pages > MAX_PAGES)
            {
                throw new GitHubApiException("GitHub gave more pages of " + page.Field + " than the tool reads");
            }

            JqValue data = await this.QueryAsync(
                body: GraphQlBody.Of(
                    query: ItemQuery.Page(field: page.Field, pullRequest: page.PullRequest),
                    strings: [("owner", page.Owner), ("repo", page.Name), ("after", cursor)],
                    number: page.Number
                ),
                cancellationToken: cancellationToken
            );
            list = List(
                item: JqOps.Field(value: JqOps.Field(value: data, name: "repository"), name: page.Kind),
                field: page.Field
            );
            nodes.AddRange(ItemExport.Nodes(list));
        }

        return nodes;
    }

    // The list on the item; for the checks, the head commit's contexts
    private static JqValue List(JqValue item, string field)
    {
        JqValue list = JqOps.Field(value: item, name: field);

        if (!StringComparer.Ordinal.Equals(x: field, y: ItemQuery.STATUS_CHECK_ROLLUP))
        {
            return list;
        }

        IReadOnlyList<JqValue> commits = ItemExport.Nodes(list);

        return commits.Count == 0
            ? JqValue.Null
            : JqOps.Field(
                value: JqOps.Field(value: JqOps.Field(value: commits[0], name: "commit"), name: "statusCheckRollup"),
                name: "contexts"
            );
    }

    private static string? NextCursor(JqValue list)
    {
        JqValue pageInfo = JqOps.Field(value: list, name: "pageInfo");

        return
            JqOps.Field(value: pageInfo, name: "hasNextPage").Kind == JqKind.TRUE
            && JqOps.Field(value: pageInfo, name: "endCursor") is { Kind: JqKind.TEXT, Text.Length: > 0 } cursor
            ? cursor.Text
            : null;
    }

    // Where the next page of one list of one item is read from
    [DebuggerDisplay("{Owner}/{Name}#{Number} {Field}")]
    private sealed record ListPage(string Owner, string Name, int Number, string Kind, string Field, bool PullRequest);
}
