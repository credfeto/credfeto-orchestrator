using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh repo view --json and gh repo edit --enable-projects: whether auto-merge is allowed through the cfwf MCP server's
// repo_view; whether projects are enabled, and enabling them, through REST (repo_view does not say, and no cfwf tool
// edits a repository's settings)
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
            JqValue repository = await this.RestJsonAsync(
                method: HttpMethod.Get,
                path: "repos/" + command.Repository,
                body: null,
                cancellationToken: cancellationToken
            );
            value = JqOps.Field(value: repository, name: "has_projects");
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
        _ = await this.RestJsonAsync(
            method: HttpMethod.Patch,
            path: "repos/" + command.Repository,
            body: Encoding.UTF8.GetBytes("{\"has_projects\":true}"),
            cancellationToken: cancellationToken
        );

        return new(Status: SUCCESS, Output: ReadOnlyMemory<byte>.Empty, Error: string.Empty);
    }
}
