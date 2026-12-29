using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh pr merge --auto --merge --match-head-commit (gh 2.106.1 pkg/cmd/pr/merge), through GraphQL (the cfwf MCP server
// arms auto-merge only in pr_hand_off and pr_finalise_dependency): nothing for a merged pull request, a failure for
// one already queued, else auto-merge with a merge commit pinned to the head, or the merge itself when GitHub says
// the pull request can merge now and its base has no merge queue
public sealed partial class GitHubApiCommandRunner
{
    private const string MERGE_STATE_QUERY =
        "query($owner:String!,$repo:String!,$number:Int!){repository(owner:$owner,name:$repo){pullRequest(number:$number)"
        + "{id,state,mergeStateStatus,isInMergeQueue,isMergeQueueEnabled}}}";

    private const string ENABLE_AUTO_MERGE =
        "mutation($id:ID!,$head:GitObjectID!){enablePullRequestAutoMerge(input:{pullRequestId:$id,mergeMethod:MERGE,"
        + "expectedHeadOid:$head}){clientMutationId}}";

    private const string MERGE_NOW =
        "mutation($id:ID!,$head:GitObjectID!){mergePullRequest(input:{pullRequestId:$id,mergeMethod:MERGE,"
        + "expectedHeadOid:$head}){clientMutationId}}";

    private static readonly string[] MergeableNow = ["CLEAN", "HAS_HOOKS", "UNSTABLE"];

    private async ValueTask<GitHubApiAnswer> MergeAsync(GitHubApiCommand command, CancellationToken cancellationToken)
    {
        (string owner, string name) = Split(command.Repository);
        JqValue data = await this.QueryAsync(
            body: GraphQlBody.Of(
                query: MERGE_STATE_QUERY,
                strings: [("owner", owner), ("repo", name)],
                number: Number(command.Number)
            ),
            cancellationToken: cancellationToken
        );
        JqValue pullRequest = JqOps.Field(value: JqOps.Field(value: data, name: "repository"), name: "pullRequest");
        string state = Field(item: pullRequest, name: "state");

        if (StringComparer.Ordinal.Equals(x: state, y: "MERGED"))
        {
            return new(Status: SUCCESS, Output: ReadOnlyMemory<byte>.Empty, Error: string.Empty);
        }

        if (JqOps.Field(value: pullRequest, name: "isInMergeQueue").Kind == JqKind.TRUE)
        {
            return Failed($"Pull request {command.Repository}#{command.Number} is already queued to merge");
        }

        bool queue = JqOps.Field(value: pullRequest, name: "isMergeQueueEnabled").Kind == JqKind.TRUE;
        bool auto =
            queue
            || !Array.Exists(array: MergeableNow, match: status =>
                StringComparer.Ordinal.Equals(x: status, y: Field(item: pullRequest, name: "mergeStateStatus"))
            );

        _ = await this.QueryAsync(
            body: GraphQlBody.Of([
                new(Name: "query", Value: auto ? ENABLE_AUTO_MERGE : MERGE_NOW, Typed: false),
                new(Name: "id", Value: Field(item: pullRequest, name: "id"), Typed: false),
                new(Name: "head", Value: command.Head, Typed: false),
            ]),
            cancellationToken: cancellationToken
        );

        return new(Status: SUCCESS, Output: ReadOnlyMemory<byte>.Empty, Error: string.Empty);
    }

    private static string Field(JqValue item, string name)
    {
        return JqOps.Field(value: item, name: name) is { Kind: JqKind.TEXT } text ? text.Text : string.Empty;
    }
}
