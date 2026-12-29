using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// What IssuePath reads and writes (slices 125 to 127 of 128 of #252), each as lib/git, lib/state, lib/github,
// lib/github-status, lib/fingerprints and lib/workflow-board ran it for oneshot's Issue block
public interface IIssuePathTools
{
    // lib/core's info and warn lines
    void Info(string message);

    void Warn(string message);

    // Whether the checkout has a .git directory
    bool HasGitDirectory(IssuePathRequest request);

    // The checkout's current branch, or null when it could not be read
    string? CurrentBranch(IssuePathRequest request);

    // A local branch for the Issue with commits ahead of main, or null when there is none or it could not be read
    string? StaleIssueBranch(IssuePathRequest request);

    // How many open pull requests have branch as their head, or null when the read failed
    int? OpenPullRequestCount(IssuePathRequest request, string branch);

    // git fetch --prune origin, git's errors hidden: whether it succeeded
    bool FetchPrune(IssuePathRequest request);

    // Whether branch is on origin: 0 yes, 1 no, anything else (or null) could not tell
    int? OriginBranchExists(IssuePathRequest request, string branch);

    // git status --porcelain of the checkout, or null when it could not be read
    string? PorcelainStatus(IssuePathRequest request);

    // Force checks out main: whether it succeeded
    bool ForceCheckoutMain(IssuePathRequest request);

    // Rebases the checkout onto origin/main: whether it succeeded
    bool RebaseOntoOriginMain(IssuePathRequest request);

    // The Issue's invocation counters, or null when they could not be read
    (int Total, int Idle)? InvocationCounts(IssuePathRequest request);

    // Whether a marker of this kind is present for the Issue: true, false, or null when it could not be read
    bool? Marked(IssuePathRequest request, string kind);

    // Writes or removes a marker of this kind for the Issue: whether the tool did
    bool Mark(IssuePathRequest request, string kind);

    bool Clear(IssuePathRequest request, string kind);

    // The fingerprint saved for the Issue, empty when there is none
    string SavedFingerprint(IssuePathRequest request);

    // The last session's diagnostic for the Issue, empty for none or when it could not be read
    string LastDiagnostic(IssuePathRequest request);

    // The text cut for display as Discord's truncate cuts it, or null when the tool failed
    string? Truncate(IssuePathRequest request, string text);

    // gh issue edit --add-label Blocked, its output thrown away
    void AddBlockedLabel(IssuePathRequest request);

    // Whether a live read of the Issue's labels shows Blocked
    bool BlockedLabelIsLive(IssuePathRequest request);

    // gh label create Blocked, its output thrown away
    void CreateBlockedLabel(IssuePathRequest request);

    // gh issue comment with this body, its errors thrown away
    void Comment(IssuePathRequest request, string body);

    // The numbers of the open pull requests that may own the Issue, or null when they could not be read
    string? StandOffCandidates(IssuePathRequest request);

    // Whether the bot owns pull request number (github pr-bot-owned): true, false, or null when that could not be read
    bool? BotOwns(IssuePathRequest request, string number);

    // fetch_issue_json: gh issue view tried the request's number of times, or null when every try failed
    ValueTask<string?> IssueJsonAsync(IssuePathRequest request, CancellationToken cancellationToken);

    // read_issue_fields: the Issue's state, title and whether it carries Blocked, or null (with its warning) when they
    // could not be read
    IssueFields? IssueFields(IssuePathRequest request, string issueJson);

    // issue_standoff_verdict's read: "assigned" or "none", or null (with its warning) when it could not be told
    string? IssueStandOff(IssuePathRequest request);

    // get_trusted_logins' read of the collaborators: the trusted logins JSON, or null (or empty) when it failed
    string? TrustedLogins(IssueEntryRequest entry);

    // item_confirmed_not_blocked_live: whether a live read of the Issue's labels shows Blocked is gone
    bool BlockedLabelIsGoneLive(IssuePathRequest request);

    // save_issue_invocation_counts: whether the tool wrote them
    bool SaveInvocationCounts(IssuePathRequest request, int total, int idle);

    // Whether the closed-takeover-checked marker is a file ([ -f ])
    bool ClosedTakeoverChecked(IssuePathRequest request);

    // mkdir -p of the session directory and touch of the closed-takeover-checked marker: whether the touch worked
    bool MarkClosedTakeoverChecked(IssuePathRequest request);

    // tag_pr_closed_issue: whether any of its labels or its comment landed on pull request number
    bool TagClosedIssuePullRequest(IssuePathRequest request, string number);

    // fetch_board_approved_items for the Issue: true when a page lists it with optionId, false when every page was read
    // and none did, null when a page could not be read before one did
    bool? ApprovedOnBoard(IssueEntryRequest entry, string optionId);

    // fetch_board_item_statuses: every key and option id the pages read set, in order, up to a page that failed
    IReadOnlyList<(string Key, string OptionId)> BoardListing(IssueEntryRequest entry);

    // _wf_lookup_item_on_board: the Issue's card presence (present, absent or unknown) and its option id
    (string Presence, string OptionId) BoardCard(IssueEntryRequest entry);
}
