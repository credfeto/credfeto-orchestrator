namespace Credfeto.Orchestrator.Run;

// What IssuePath reads and writes (slices 125 and 126 of 128 of #252), each as lib/git, lib/state, lib/github and
// lib/github-status ran it for oneshot's Issue block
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

    // Whether pull request number has a commit by the bot: true, false, or null when its commits could not be read
    bool? HasBotAuthoredCommit(IssuePathRequest request, string number);
}
