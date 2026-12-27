using System;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// An unchanged Issue's checkout (slice 126 of 128 of #252): recover_orphaned_branch's return to main from a branch origin
// no longer has, then resolve_resumable_issue_branch's stalled branch with no open pull request. Either is worked
public sealed partial class IssuePath
{
    private const string MAIN = "main";

    // The most lines of uncommitted changes the orphaned branch's warning lists
    private const int DIRTY_LINES = 20;

    // A work verdict for a recovered or resumable checkout, die's for a recovery that failed part-way, null for neither
    private IssuePathDecision? RecoverOrResume(IssuePathRequest request)
    {
        bool recovered = this.RecoverOrphanedBranch(request: request, died: out string? died);

        if (died is not null)
        {
            return IssuePathDecision.Dies(died);
        }

        if (recovered)
        {
            this._tools.Info(
                Prefix(request) + ": fingerprint unchanged but repo was on an orphaned branch - re-running"
            );

            return IssuePathDecision.Worked(fingerprint: string.Empty, idleAdvance: false);
        }

        string? resumable = this.ResumableBranch(request);

        if (resumable is null)
        {
            return null;
        }

        this._tools.Info(
            Prefix(request)
                + ": fingerprint unchanged but branch '"
                + resumable
                + "' has commits ahead of main and no open PR - resuming stalled work"
        );

        return IssuePathDecision.Worked(fingerprint: string.Empty, idleAdvance: false);
    }

    // true when the checkout was on a branch origin no longer has and is back on main; only a definite "not on origin"
    // leads to the forced checkout, which discards local work. died is die's message when the return failed part-way
    private bool RecoverOrphanedBranch(IssuePathRequest request, out string? died)
    {
        died = null;

        if (!this._tools.HasGitDirectory(request))
        {
            return false;
        }

        string? branch = this._tools.CurrentBranch(request);

        if (branch is null || StringComparer.Ordinal.Equals(x: branch, y: MAIN) || !this._tools.FetchPrune(request))
        {
            return false;
        }

        string where = "'" + branch + "' for " + request.Repository;
        int? exists = this._tools.OriginBranchExists(request: request, branch: branch);

        if (exists != 1)
        {
            if (exists != 0)
            {
                this._tools.Warn(
                    "Could not read whether branch " + where + " still exists on origin - leaving the checkout as it is"
                );
            }

            return false;
        }

        if (!this.WarnOfDiscardedChanges(request: request, branch: branch))
        {
            return false;
        }

        this._tools.Warn(
            "Branch '" + branch + "' no longer exists on origin for " + request.Repository + " - returning to main"
        );

        died = this.ReturnToMain(request: request, branch: branch);

        return died is null;
    }

    // The warning naming what the forced checkout discards; false when the changes could not be listed (the checkout
    // is then left alone)
    private bool WarnOfDiscardedChanges(IssuePathRequest request, string branch)
    {
        string? dirty = this._tools.PorcelainStatus(request);

        if (dirty is null)
        {
            this._tools.Warn(
                "Could not list the uncommitted changes on orphaned branch '"
                    + branch
                    + "' for "
                    + request.Repository
                    + " - leaving the checkout as it is"
            );

            return false;
        }

        if (dirty.Length > 0)
        {
            string listed = string.Join(separator: '\n', values: dirty.Split('\n').Take(DIRTY_LINES));
            this._tools.Warn(
                "Branch '"
                    + branch
                    + "' for "
                    + request.Repository
                    + " is orphaned (no longer exists on origin) AND has uncommitted changes that are about to be"
                    + " discarded by the recovery below - this usually means a prior session's commit never landed"
                    + " (e.g. its backgrounding attempt was denied by a container hook and misread as still running,"
                    + " #1281). Files affected:\n"
                    + listed
            );
        }

        return true;
    }

    // die's message when the checkout of main or the rebase onto origin/main failed, else null
    private string? ReturnToMain(IssuePathRequest request, string branch)
    {
        if (!this._tools.ForceCheckoutMain(request))
        {
            return "Failed to switch to main after orphaned branch '" + branch + "' for " + request.Repository;
        }

        return this._tools.RebaseOntoOriginMain(request)
            ? null
            : "Failed to rebase origin/main after orphaned branch recovery for " + request.Repository;
    }

    // A stale branch for the Issue that no open pull request has as its head; a count that cannot be read counts as one
    private string? ResumableBranch(IssuePathRequest request)
    {
        string? branch = this._tools.StaleIssueBranch(request);

        if (string.IsNullOrEmpty(branch))
        {
            return null;
        }

        return this._tools.OpenPullRequestCount(request: request, branch: branch) == 0 ? branch : null;
    }
}
