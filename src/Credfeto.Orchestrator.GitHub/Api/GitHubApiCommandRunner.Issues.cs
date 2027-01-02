using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh issue list --search and gh issue create, through the cfwf MCP server (slice 139 of 140 of #252): the open issues
// whose titles issue_search finds (titleOnly, so a body that quotes the title is never a match), as
// [{"number":...,"title":...}], and a new issue's URL. An issue created without a priority is an automation tracker
// (issue_create_tracker: no priority label and no board card, as gh created it; every label must already exist); one
// with a priority goes through issue_create, which also puts it on the Workflow board as Not Started
public sealed partial class GitHubApiCommandRunner
{
    private static readonly string[] ListFields = ["number", "title"];

    private async ValueTask<GitHubApiAnswer> IssueListAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        string[] fields = command.Fields.Split(',', StringSplitOptions.TrimEntries);

        if (!fields.All(field => ListFields.Contains(value: field, comparer: StringComparer.Ordinal)))
        {
            return new(Status: USAGE, Output: ReadOnlyMemory<byte>.Empty, Error: "github-api: unknown --json field");
        }

        JqValue found = await this.McpAsync(
            tool: "issue_search",
            arguments: new(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(command.Repository),
                ["text"] = McpArgument.Of(command.Text),
                ["state"] = McpArgument.Of("open"),
                ["limit"] = McpArgument.Of(command.Limit),
                ["titleOnly"] = McpArgument.Of(true),
            },
            cancellationToken: cancellationToken
        );
        IReadOnlyList<JqValue> matches = JqOps.Field(value: found, name: "issues") is { Kind: JqKind.ARRAY } list
            ? list.Items
            : throw new GitHubApiException("the cfwf MCP server's issue_search gave no issues");
        string[] picked = [.. fields.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        IEnumerable<JqValue> issues = matches
            .Where(static node => node.Kind == JqKind.DICTIONARY && node.Properties.Count > 0)
            .Select(node => Picked(value: node, names: picked));
        JqValue printed = JqValue.FromArray([.. issues]);

        return Printed(printed);
    }

    private async ValueTask<GitHubApiAnswer> IssueCreateAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        bool tracker = command.Priority.Length == 0;
        Dictionary<string, JsonElement> arguments = new(StringComparer.Ordinal)
        {
            ["repo"] = McpArgument.Of(command.Repository),
            ["title"] = McpArgument.Of(command.Text),
            ["body"] = McpArgument.Of(command.Body),
            ["labels"] = McpArgument.Of(command.Labels),
        };

        if (!tracker)
        {
            arguments["priority"] = McpArgument.Of(command.Priority);
        }

        string tool = tracker ? "issue_create_tracker" : "issue_create";
        JqValue created = await this.McpAsync(tool: tool, arguments: arguments, cancellationToken: cancellationToken);

        return JqOps.Field(value: created, name: "url") is { Kind: JqKind.TEXT } url
            ? Succeeded(url.Text + "\n")
            : Failed("the cfwf MCP server gave no URL for the new issue");
    }
}
