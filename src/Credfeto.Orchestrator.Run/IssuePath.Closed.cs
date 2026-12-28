namespace Credfeto.Orchestrator.Run;

// An Issue that is no longer open (slice 127 of 128 of #252), as oneshot's Issue block took it: once per closed Issue
// (the closed-takeover-checked marker), a pull request for it that someone else owns is tagged for investigation,
// and the marker is written unless the check could not be told or the tagging landed nothing, so it is tried again
// next tick. The Issue itself is always skipped as not open
public sealed partial class IssuePath
{
    private const string CLOSED_TAKEOVER_CHECKED = "closed-takeover-checked";

    private IssuePathDecision Closed(IssueEntryRequest entry, IssuePathRequest request)
    {
        if (!this._tools.ClosedTakeoverChecked(request))
        {
            this.CheckClosedTakeover(entry: entry, request: request);
        }

        this._tools.Info(Prefix(request) + " is no longer open - skipping");

        return IssuePathDecision.Skipped(counter: NotOpenCounter, status: "no longer open - skipping");
    }

    private void CheckClosedTakeover(IssueEntryRequest entry, IssuePathRequest request)
    {
        // find_human_taken_over_pr_for_issue: no login or no trusted logins is a check that could not be told
        string? trusted = request.Me.Length == 0 ? null : this.TrustedLoginsFor(entry);
        string? other = null;
        bool known =
            trusted is not null
            && this.OthersPullRequest(request: request with { TrustedLogins = trusted }, number: out other);

        if (known && other is not null)
        {
            string tagging =
                Prefix(request)
                + " is closed but PR #"
                + other
                + ", which another user owns, is still open - tagging for investigation";
            this._tools.Info(tagging);

            if (!this._tools.TagClosedIssuePullRequest(request: request, number: other))
            {
                string failed =
                    "Failed to tag PR #"
                    + other
                    + " in "
                    + request.Repository
                    + " for closed Issue #"
                    + request.Number
                    + " - will retry next tick";
                this._tools.Warn(failed);
                known = false;
            }
        }

        if (known && !this._tools.MarkClosedTakeoverChecked(request))
        {
            string unwritten =
                "Failed to write closed-takeover marker for Issue #"
                + request.Number
                + " - the check will repeat next tick";
            this._tools.Warn(unwritten);
        }
    }
}
