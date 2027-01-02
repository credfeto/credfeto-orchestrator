using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh repo view --json and gh repo edit --enable-projects, through the cfwf MCP server: whether auto-merge is allowed
// (repo_view), whether the Projects feature is on (repo_projects_status) and turning it on (repo_projects_enable, a
// tool of the server's Admin mode, which the tool's client asks for)
public sealed partial class GitHubApiCommandRunner
{
    private const string AUTO_MERGE_ALLOWED = "autoMergeAllowed";

    private const string PROJECTS_ENABLED = "hasProjectsEnabled";

    private async ValueTask<GitHubApiAnswer> RepositoryViewAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        JqValue value;

        if (StringComparer.Ordinal.Equals(x: command.Fields, y: AUTO_MERGE_ALLOWED))
        {
            JqValue viewed = await this.McpAsync(
                tool: "repo_view",
                arguments: new(StringComparer.Ordinal) { ["repo"] = McpArgument.Of(command.Repository) },
                cancellationToken: cancellationToken
            );
            value = JqOps.Field(value: viewed, name: "allowAutoMerge");
        }
        else if (StringComparer.Ordinal.Equals(x: command.Fields, y: PROJECTS_ENABLED))
        {
            _ = Split(command.Repository);
            JqValue status = await this.McpAsync(
                tool: "repo_projects_status",
                arguments: new(StringComparer.Ordinal) { ["repo"] = McpArgument.Of(command.Repository) },
                cancellationToken: cancellationToken
            );
            value = JqOps.Field(value: status, name: "enabled");
        }
        else
        {
            return new(Status: USAGE, Output: ReadOnlyMemory<byte>.Empty, Error: "github-api: unknown --json field");
        }

        JqValue answer = JqValue.FromObject([new(Name: command.Fields, Value: value)]);

        return Answered(value: answer, jq: command.Jq);
    }

    private async ValueTask<GitHubApiAnswer> RepositoryEditAsync(
        GitHubApiCommand command,
        CancellationToken cancellationToken
    )
    {
        _ = Split(command.Repository);
        JqValue enabled = await this.McpAsync(
            tool: "repo_projects_enable",
            arguments: new(StringComparer.Ordinal) { ["repo"] = McpArgument.Of(command.Repository) },
            cancellationToken: cancellationToken
        );

        return JqOps.Field(value: enabled, name: "enabled").Kind == JqKind.TRUE
            ? new(Status: SUCCESS, Output: ReadOnlyMemory<byte>.Empty, Error: string.Empty)
            : Failed("the cfwf MCP server did not turn Projects on for " + command.Repository);
    }
}
