using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// The Workflow board calls (slice 139 of 140 of #252), each one cfwf MCP server tool: the projects linked to the
// repository (workflow_project_list, printed without their cards), the board made when none is linked
// (workflow_project_create), a user added to it as a writer (workflow_project_invite_collaborator), an item put on it
// with its Status left alone (workflow_item_add, printing the board item's id) and an item's Status set by the state's
// name (workflow_status_set). The human-only state is refused here, before any call, as the server refuses it too:
// nothing the tool runs can move an item past the plan gate
public sealed partial class GitHubApiCommandRunner
{
    private const string HUMAN_ONLY_STATE = "Approved";

    private const string WRITER = "Writer";

    private ValueTask<GitHubApiAnswer> BoardAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        return command.Operation switch
        {
            GitHubApiOperation.BOARD_PROJECTS => this.ProjectsAsync(command: command, cancellationToken),
            GitHubApiOperation.BOARD_CREATE => this.ProjectCreateAsync(command: command, cancellationToken),
            GitHubApiOperation.BOARD_INVITE => this.ProjectInviteAsync(command: command, cancellationToken),
            GitHubApiOperation.BOARD_ADD => this.ItemAddAsync(command: command, cancellationToken),
            _ => this.StatusSetAsync(command: command, cancellationToken),
        };
    }

    // [{"closed":...,"id":...,"number":...,"title":...}...], one entry a linked project, in the server's order
    private async ValueTask<GitHubApiAnswer> ProjectsAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        JqValue listed = await this.McpAsync(
            tool: "workflow_project_list",
            arguments: RepositoryArguments(command),
            cancellationToken: cancellationToken
        );
        IReadOnlyList<JqValue> projects = JqOps.Field(value: listed, name: "projects") is { Kind: JqKind.ARRAY } list
            ? list.Items
            : throw new GitHubApiException("the cfwf MCP server's workflow_project_list gave no projects");
        IEnumerable<JqValue> summaries = projects.Select(static project =>
            Picked(value: project, names: ["closed", "id", "number", "title"])
        );

        JqValue printed = JqValue.FromArray([.. summaries]);

        return Printed(printed);
    }

    // {"created":...,"id":...,"number":...}: the board linked to the repository, made by this call or found
    private async ValueTask<GitHubApiAnswer> ProjectCreateAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        JqValue created = await this.McpAsync(
            tool: "workflow_project_create",
            arguments: RepositoryArguments(command),
            cancellationToken: cancellationToken
        );
        JqValue project = JqValue.FromObject([
            new(Name: "created", Value: JqOps.Field(value: created, name: "created")),
            new(Name: "id", Value: JqOps.Field(value: created, name: "nodeId")),
            new(Name: "number", Value: JqOps.Field(value: created, name: "number")),
        ]);

        JqValue id = JqOps.Field(value: project, name: "id");

        return id is { Kind: JqKind.TEXT, Text.Length: > 0 }
            ? Printed(project)
            : Failed("the cfwf MCP server gave no node id for the board of " + command.Repository);
    }

    private async ValueTask<GitHubApiAnswer> ProjectInviteAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        Dictionary<string, JsonElement> arguments = RepositoryArguments(command);
        arguments["login"] = McpArgument.Of(command.Login);
        arguments["role"] = McpArgument.Of(WRITER);
        _ = await this.McpAsync(
            tool: "workflow_project_invite_collaborator",
            arguments: arguments,
            cancellationToken: cancellationToken
        );

        return new(Status: SUCCESS, Output: ReadOnlyMemory<byte>.Empty, Error: string.Empty);
    }

    // The board item's id on a line
    private async ValueTask<GitHubApiAnswer> ItemAddAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        Dictionary<string, JsonElement> arguments = ItemArguments(command);
        JqValue added = await this.McpAsync(
            tool: "workflow_item_add",
            arguments: arguments,
            cancellationToken: cancellationToken
        );
        JqValue item = JqOps.Field(value: added, name: "itemId");
        string url = ItemUrl(command);

        return item is { Kind: JqKind.TEXT, Text.Length: > 0 } && !item.Text.Contains('\n', StringComparison.Ordinal)
            ? Succeeded(item.Text + "\n")
            : Failed("the cfwf MCP server gave no board item id for " + url);
    }

    private async ValueTask<GitHubApiAnswer> StatusSetAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        if (IsHumanOnly(command.Text))
        {
            return new(
                Status: USAGE,
                Output: ReadOnlyMemory<byte>.Empty,
                Error: "github-api: only a human moves an item to that state"
            );
        }

        Dictionary<string, JsonElement> arguments = ItemArguments(command);
        arguments["status"] = McpArgument.Of(command.Text);
        _ = await this.McpAsync(
            tool: "workflow_status_set",
            arguments: arguments,
            cancellationToken: cancellationToken
        );

        return new(Status: SUCCESS, Output: ReadOnlyMemory<byte>.Empty, Error: string.Empty);
    }

    // The human-only state in any case and with any white space around it
    public static bool IsHumanOnly(string state)
    {
        return StringComparer.OrdinalIgnoreCase.Equals(x: state.Trim(), y: HUMAN_ONLY_STATE);
    }

    private static Dictionary<string, JsonElement> RepositoryArguments(GitHubApiCommand command)
    {
        _ = Split(command.Repository);

        return new(StringComparer.Ordinal) { ["repo"] = McpArgument.Of(command.Repository) };
    }

    // The value's fields of those names, in that order (null for one it lacks)
    private static JqValue Picked(JqValue value, IReadOnlyList<string> names)
    {
        return JqValue.FromObject([.. names.Select(name => Property(value: value, name: name))]);
    }

    private static JqProperty Property(JqValue value, string name)
    {
        JqValue field = JqOps.Field(value: value, name: name);

        return new(Name: name, Value: field);
    }

    // The value as compact JSON on a line
    private static GitHubApiAnswer Printed(JqValue value)
    {
        string json = JqFormatter.ToJson(value);

        return Succeeded(json + "\n");
    }
}
