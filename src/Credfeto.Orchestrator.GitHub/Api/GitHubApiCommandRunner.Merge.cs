using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh pr merge --auto --merge --match-head-commit, through the cfwf MCP server's pr_auto_merge: the pull request is
// merged at once when it can merge now, joins the merge queue, or gets auto-merge with a merge commit, always pinned
// to the head given. Anything else (refused, not found, not armed, a write that may or may not have happened) fails
// with the server's outcome and message
public sealed partial class GitHubApiCommandRunner
{
    private static readonly string[] MergeAccepted = ["Merged", "Queued", "AutoMergeOn"];

    private async ValueTask<GitHubApiAnswer> MergeAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        JqValue result = await this.McpAsync(
            tool: "pr_auto_merge",
            arguments: new(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(command.Repository),
                ["pr"] = McpArgument.Of(Number(command.Number)),
                ["headSha"] = McpArgument.Of(command.Head),
            },
            cancellationToken: cancellationToken
        );

        string outcome = Outcome(result);

        bool accepted = Array.Exists(array: MergeAccepted, match: name =>
            StringComparer.Ordinal.Equals(x: name, y: outcome)
        );

        if (accepted)
        {
            return new(Status: SUCCESS, Output: ReadOnlyMemory<byte>.Empty, Error: string.Empty);
        }

        string message = Message(result);

        return Failed("the pull request was not merged or armed: " + outcome + ": " + message);
    }
}
