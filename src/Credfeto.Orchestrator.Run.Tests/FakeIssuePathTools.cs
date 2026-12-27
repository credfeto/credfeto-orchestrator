using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run.Tests;

// IssuePath's reads as a test sets them, each call recorded by name
internal sealed class FakeIssuePathTools : IIssuePathTools
{
    public List<string> Calls { get; } = [];

    public bool GitDirectory { get; set; } = true;

    public string? Branch { get; set; } = "main";

    public string? Stale { get; set; }

    public (int Total, int Idle)? Counts { get; set; } = (0, 0);

    public bool? Marked { get; set; } = true;

    public string Saved { get; set; } = string.Empty;

    public bool HasGitDirectory(IssuePathRequest request)
    {
        this.Calls.Add("git-dir");

        return this.GitDirectory;
    }

    public string? CurrentBranch(IssuePathRequest request)
    {
        this.Calls.Add("current-branch");

        return this.Branch;
    }

    public string? StaleIssueBranch(IssuePathRequest request)
    {
        this.Calls.Add("stale-issue-branch");

        return this.Stale;
    }

    public (int Total, int Idle)? InvocationCounts(IssuePathRequest request)
    {
        this.Calls.Add("invocations");

        return this.Counts;
    }

    public bool? PlanBlockMarked(IssuePathRequest request)
    {
        this.Calls.Add("plan-block");

        return this.Marked;
    }

    public string SavedFingerprint(IssuePathRequest request)
    {
        this.Calls.Add("saved-fingerprint");

        return this.Saved;
    }
}
