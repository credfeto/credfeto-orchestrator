using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The steps the tick runs in this process that bash ran as the tool's commands (slice 128 of 128 of #252): each takes
// the request bash sent (its NUL-ended fields, as text) and gives the answer's fields, or null when it is not a request
// the step takes; and the few commands main's glue still ran
public interface ITickSteps
{
    // run pr-path
    ValueTask<IReadOnlyList<string>?> PullRequestPathAnswerAsync(
        IReadOnlyList<string> request,
        CancellationToken cancellationToken
    );

    // run issue-path
    ValueTask<IReadOnlyList<string>?> IssuePathAnswerAsync(
        IReadOnlyList<string> request,
        CancellationToken cancellationToken
    );

    // run work-prepare, work-ready, work-start or work-prompts, given its name=value records
    ValueTask<IReadOnlyList<string>?> WorkStepAnswerAsync(
        string step,
        IReadOnlyList<string> records,
        CancellationToken cancellationToken
    );

    // run session, given its NAME=value records
    ValueTask<IReadOnlyList<string>?> SessionRunAnswerAsync(
        IReadOnlyList<string> records,
        CancellationToken cancellationToken
    );

    // The commit origin/main names in the checkout, empty when there is none
    string OriginMain(string checkout);

    // pr_json_lowest_closing_issue: the number, or null when there is none
    string? LowestClosingIssue(string command, string pullRequestJson, string repository);

    // state link-pivot-dir: its exit status and the words it printed
    TickLinkOutcome LinkPivotDirectory(
        string command,
        string issueDirectory,
        string pullRequestDirectory,
        string activity
    );

    // load_token_for_owner: the token (empty for none) and why a token file was not read (empty when it was, or absent)
    TickOwnerToken OwnerToken(string configDirectory, string owner);

    // remove_podman_secrets for the agent container's three secrets: the tool's exit status (0 or 1 when it answered)
    int RemoveSecrets(string command, string container);

    // resolve_gh_me: the login, empty when it cannot be resolved (having warned)
    ValueTask<string> ResolveLoginAsync(CancellationToken cancellationToken);
}
