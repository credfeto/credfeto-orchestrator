using System;

namespace Credfeto.Orchestrator.Run;

// The stand-off from a pull request someone else owns (#1745), as lib/github's find_human_taken_over_pr_for_issue
// answers it after the fingerprint: the open pull requests that may own the Issue, and for each in turn whether the bot
// owns it by its assignees (github pr-bot-owned); the first the bot does not own is someone else's. Checked after the
// unchanged-fingerprint skip, so an idle Issue never pays for these reads
public sealed partial class IssuePath
{
    // Skipped when someone else owns the Issue's pull request or that could not be told, else null
    private IssuePathDecision? StandOff(IssuePathRequest request)
    {
        bool known = this.OthersPullRequest(request: request, number: out string? other);

        if (!known)
        {
            string failed = "Failed to check who owns the linked PRs of " + Prefix(request) + SKIPPING;
            this._tools.Warn(failed);

            return IssuePathDecision.Skipped(
                counter: ErrorCounter,
                status: "failed to check who owns the linked PRs" + SKIPPING
            );
        }

        if (other is null)
        {
            return null;
        }

        string standingOff = Prefix(request) + ": PR #" + other + " is assigned to another user - standing off";
        this._tools.Info(standingOff);
        string status = "linked PR #" + other + " is assigned to another user - standing off";

        return IssuePathDecision.Skipped(counter: HumanDrivenCounter, status: status);
    }

    // false when it could not be told; number is the pull request someone else owns, null for none
    private bool OthersPullRequest(IssuePathRequest request, out string? number)
    {
        number = null;

        string? candidates = request.Me.Length == 0 ? null : this._tools.StandOffCandidates(request);

        if (candidates is null)
        {
            return false;
        }

        foreach (string candidate in candidates.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            bool? bot = this._tools.BotOwns(request: request, number: candidate);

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
