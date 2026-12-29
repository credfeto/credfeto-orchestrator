using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// The label, comment and invitation writes, through the cfwf MCP server: label_add (only a label the repository has,
// as gh pr edit --add-label found it), label_remove, comment_add, label_create (only a label the repository lacks, as
// gh label create without --force refused an existing one) and repo_invitation_accept. An edit prints the item's URL
// and a comment the comment's, as gh did
public sealed partial class GitHubApiCommandRunner
{
    private async ValueTask<GitHubApiAnswer> LabelAddAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        string? label = await this.RepositoryLabelAsync(
            repository: command.Repository,
            label: command.Text,
            cancellationToken: cancellationToken
        );

        if (label is null)
        {
            return Failed($"'{command.Text}' not found");
        }

        return await this.LabelChangeAsync(
            tool: "label_add",
            command: command,
            label: label,
            cancellationToken: cancellationToken
        );
    }

    private ValueTask<GitHubApiAnswer> LabelRemoveAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        return this.LabelChangeAsync(
            tool: "label_remove",
            command: command,
            label: command.Text,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<GitHubApiAnswer> LabelChangeAsync(
        string tool,
        GitHubApiCommand command,
        string label,
        CancellationToken cancellationToken
    )
    {
        Dictionary<string, JsonElement> arguments = ItemArguments(command);
        arguments["labels"] = McpArgument.Of([label]);
        _ = await this.McpAsync(tool: tool, arguments: arguments, cancellationToken: cancellationToken);

        return Succeeded(ItemUrl(command) + "\n");
    }

    private async ValueTask<GitHubApiAnswer> CommentAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        Dictionary<string, JsonElement> arguments = ItemArguments(command);
        arguments["body"] = McpArgument.Of(command.Body);
        JqValue result = await this.McpAsync(
            tool: "comment_add",
            arguments: arguments,
            cancellationToken: cancellationToken
        );

        return
            StringComparer.Ordinal.Equals(x: Outcome(result), y: "Posted")
            && JqOps.Field(value: result, name: "url") is { Kind: JqKind.TEXT } url
            ? Succeeded(url.Text + "\n")
            : Failed("the comment was not posted: " + Outcome(result) + ": " + Message(result));
    }

    private async ValueTask<GitHubApiAnswer> LabelCreateAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        string? existing = await this.RepositoryLabelAsync(
            repository: command.Repository,
            label: command.Text,
            cancellationToken: cancellationToken
        );

        if (existing is not null)
        {
            return Failed(
                $"label with name \"{existing}\" already exists; use `--force` to update its color and description"
            );
        }

        _ = await this.McpAsync(
            tool: "label_create",
            arguments: new(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(command.Repository),
                ["name"] = McpArgument.Of(command.Text),
                ["description"] = McpArgument.Of(command.Description),
                ["color"] = McpArgument.Of(command.Color),
            },
            cancellationToken: cancellationToken
        );

        return new(Status: SUCCESS, Output: ReadOnlyMemory<byte>.Empty, Error: string.Empty);
    }

    private async ValueTask<GitHubApiAnswer> InvitationAcceptAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        JqValue result = await this.McpAsync(
            tool: "repo_invitation_accept",
            arguments: new(StringComparer.Ordinal)
            {
                ["owner"] = McpArgument.Of(command.Owner),
                ["id"] = McpArgument.Of(command.Number),
            },
            cancellationToken: cancellationToken
        );

        return StringComparer.Ordinal.Equals(x: Outcome(result), y: "Accepted")
            ? new(Status: SUCCESS, Output: ReadOnlyMemory<byte>.Empty, Error: string.Empty)
            : Failed("the invitation was not accepted: " + Outcome(result) + ": " + Message(result));
    }

    // The repository's label of that name in any case, in the repository's spelling; null when it has none
    private async ValueTask<string?> RepositoryLabelAsync(
        string repository,
        string label,
        CancellationToken cancellationToken
    )
    {
        JqValue result = await this.McpAsync(
            tool: "label_list",
            arguments: new(StringComparer.Ordinal) { ["repo"] = McpArgument.Of(repository) },
            cancellationToken: cancellationToken
        );

        return JqOps.Field(value: result, name: "labels") is { Kind: JqKind.ARRAY } labels
            ? labels
                .Items.Where(static name => name.Kind == JqKind.TEXT)
                .Select(static name => name.Text)
                .FirstOrDefault(name => StringComparer.OrdinalIgnoreCase.Equals(x: name, y: label))
            : throw new GitHubApiException("the cfwf MCP server's label_list gave no labels");
    }

    private static Dictionary<string, JsonElement> ItemArguments(GitHubApiCommand command)
    {
        return new(StringComparer.Ordinal)
        {
            ["repo"] = McpArgument.Of(command.Repository),
            [command.PullRequest ? "pr" : "issue"] = McpArgument.Of(Number(command.Number)),
        };
    }

    private static string ItemUrl(GitHubApiCommand command)
    {
        return "https://github.com/"
            + command.Repository
            + (command.PullRequest ? "/pull/" : "/issues/")
            + command.Number;
    }

    private static string Outcome(JqValue result)
    {
        return JqOps.Field(value: result, name: "outcome") is { Kind: JqKind.TEXT } outcome ? outcome.Text : "unknown";
    }

    private static string Message(JqValue result)
    {
        return JqOps.Field(value: result, name: "message") is { Kind: JqKind.TEXT } message
            ? message.Text
            : string.Empty;
    }
}
