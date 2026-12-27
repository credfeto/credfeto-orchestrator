namespace Credfeto.Orchestrator.Run;

// What IssuePath reads (slice 125 of 128 of #252). Every one is a read: the path writes nothing, so a refusal always
// leaves bash to take the Issue as it did before
public interface IIssuePathTools
{
    // Whether the checkout has a .git directory
    bool HasGitDirectory(IssuePathRequest request);

    // The checkout's current branch, or null when it could not be read
    string? CurrentBranch(IssuePathRequest request);

    // A local branch for the Issue with commits ahead of main, or null when there is none or it could not be read
    string? StaleIssueBranch(IssuePathRequest request);

    // The Issue's invocation counters, or null when they could not be read
    (int Total, int Idle)? InvocationCounts(IssuePathRequest request);

    // Whether the plan-block self-heal marker is present: true, false, or null when it could not be read
    bool? PlanBlockMarked(IssuePathRequest request);

    // The fingerprint saved for the Issue, empty when there is none
    string SavedFingerprint(IssuePathRequest request);
}
