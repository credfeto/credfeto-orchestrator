using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The steps PullRequestPath takes (slice 127 of 128 of #252), each as oneshot's main and lib ran it, its own lines
// printed: the pull-request steps by the run's components (PullRequestRead, PullRequestBlocked, PullRequestBlockedSide,
// PullRequestBlockedNotice, PullRequestStandOff and PullRequestRest), each answering its verdict (refused when it could
// not run), and the pivot's Issue steps
public interface IPullRequestPathSteps
{
    // lib/core's info and warn lines
    void Info(string message);

    void Warn(string message);

    // resolve_gh_me: the login, or null after its warning when it could not be read
    ValueTask<byte[]?> ResolveLoginAsync(PullRequestPathRequest request, CancellationToken cancellationToken);

    // fetch_pr_json and read_pr_fields with the login (empty for none), read_pr_fields' warning printed
    ValueTask<PullRequestPathRead> ReadAsync(
        PullRequestPathRequest request,
        ReadOnlyMemory<byte> login,
        CancellationToken cancellationToken
    );

    // The Blocked step: blocked, still-blocked, unknown, died, unblocked (re-armed) or refused
    string Blocked(PullRequestPathRequest request, PullRequestOpenRead read);

    // The Blocked side: auto-unblocked, blocked, blocked-unmarked, died or refused
    string BlockedSide(PullRequestPathRequest request, PullRequestOpenRead read);

    // The Discord blocked notice: posted, skipped, unbuilt, failed or refused
    string BlockedNotice(PullRequestPathRequest request);

    // require_trusted_logins and pr_standoff_verdict: the verdict and the trusted logins
    (string Verdict, byte[] Logins) StandOff(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> login
    );

    // require_trusted_logins alone: the logins, null after its warning, and whether the step refused
    (byte[]? Logins, bool Refused) TrustedLogins(PullRequestPathRequest request);

    // The rest of the path from the comment reads, with the pivot's Issue check for an unchanged pull request
    ValueTask<PullRequestPathRest> RestAsync(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> login,
        ReadOnlyMemory<byte> trustedLogins,
        Func<bool>? issueChanged,
        CancellationToken cancellationToken
    );

    // The pivot's lookup (find_open_nonblocked_pr_for_repo, github own-open-prs): the newest open pull request the bot
    // owns by its assignees (#1745), as $(...) gives what the tool printed (empty for none), null when the read failed
    string? OwnOpenPullRequest(PullRequestPathRequest request, ReadOnlyMemory<byte> login);

    // fetch_issue_json: the Issue's JSON, null when every attempt failed
    ValueTask<byte[]?> FetchIssueAsync(PullRequestPathRequest request, CancellationToken cancellationToken);

    // read_issue_fields and issue_field state: the state (empty when the field is) and whether it carries Blocked, null
    // after read_issue_fields' warning
    (string State, bool Blocked)? IssueFields(PullRequestPathRequest request, ReadOnlyMemory<byte> issueJson);

    // The Issue's closed-pr-tagged marker: whether it is there, and writing it (mkdir -p and touch)
    bool ClosedTagged(PullRequestPathRequest request);

    bool MarkClosedTagged(PullRequestPathRequest request);

    // tag_pr_closed_issue: whether anything landed on the pull request
    bool TagClosedIssue(PullRequestPathRequest request, string pullRequest);

    // The Issue's Blocked step (reset_issue_invocation_counts_if_capped and its re-arm), as Blocked answers
    string IssueBlocked(PullRequestPathRequest request, bool blocked);

    // mark_capped_block_for_forgiveness Issue
    void ForgiveIssue(PullRequestPathRequest request, ReadOnlyMemory<byte> login);

    // fingerprint_issue_json with the trusted logins and the plan answer, null when it failed, and
    // load_issue_fingerprint
    string? IssueFingerprint(
        PullRequestPathRequest request,
        ReadOnlyMemory<byte> issueJson,
        ReadOnlyMemory<byte> logins
    );

    string SavedIssueFingerprint(PullRequestPathRequest request);
}
