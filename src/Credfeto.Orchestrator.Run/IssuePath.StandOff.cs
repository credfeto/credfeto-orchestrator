using System;

namespace Credfeto.Orchestrator.Run;

// The stand-off from a pull request a human has taken over (slice 126 of 128 of #252), as lib/github's
// find_human_taken_over_pr_for_issue answered it after the fingerprint: the open pull requests that may own the Issue,
// and for each in turn whether the bot has a commit on it; the first without one is the human's. Checked after the
// unchanged-fingerprint skip, so an idle Issue never pays for these reads
public sealed partial class IssuePath
{
    // Skipped when a human is developing the Issue's pull request or that could not be told, else null
    private IssuePathDecision? StandOff(IssuePathRequest request)
    {
        bool known = this.HumanPullRequest(request: request, number: out string? human);

        if (!known)
        {
            string failed = "Failed to check for a human-driven PR for " + Prefix(request) + SKIPPING;
            this._tools.Warn(failed);

            return IssuePathDecision.Skipped(
                counter: ErrorCounter,
                status: "failed to check for a human-driven PR" + SKIPPING
            );
        }

        if (human is null)
        {
            return null;
        }

        string standingOff = Prefix(request) + ": PR #" + human + " is being developed by a human - standing off";
        this._tools.Info(standingOff);
        string status = "linked PR #" + human + " is being developed by a human - standing off";

        return IssuePathDecision.Skipped(counter: HumanDrivenCounter, status: status);
    }

    // false when it could not be told; number is the human's pull request, null for none
    private bool HumanPullRequest(IssuePathRequest request, out string? number)
    {
        number = null;

        string? candidates = request.Me.Length == 0 ? null : this._tools.StandOffCandidates(request);

        if (candidates is null)
        {
            return false;
        }

        foreach (string candidate in candidates.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            bool? bot = this._tools.HasBotAuthoredCommit(request: request, number: candidate);

            if (bot is null)
            {
                return false;
            }

            if (bot == false)
            {
                number = candidate;

                return true;
            }
        }

        return true;
    }
}
