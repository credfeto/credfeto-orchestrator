using System;

namespace Credfeto.Orchestrator.Run;

// The assignee stand-off of an open Issue (slice 127 of 128 of #252), as issue_standoff_verdict and oneshot's case on it
// took it: an Issue assigned to someone other than the bot stands off; no login, or assignees the tool could not read,
// skips it this tick rather than work an Issue a human may hold
public sealed partial class IssuePath
{
    private const string ASSIGNED = "assigned";

    private const string NONE = "none";

    // Skipped when the Issue stands off or that could not be told, else null
    private IssuePathDecision? AssigneeStandOff(IssuePathRequest request)
    {
        if (request.Me.Length == 0)
        {
            this._tools.Warn("Failed to determine current GitHub user for " + Prefix(request) + SKIPPING);

            return IssuePathDecision.Skipped(
                counter: ErrorCounter,
                status: "failed to determine current GitHub user" + SKIPPING
            );
        }

        string? answer = this._tools.IssueStandOff(request);

        if (StringComparer.Ordinal.Equals(x: answer, y: NONE))
        {
            return null;
        }

        if (StringComparer.Ordinal.Equals(x: answer, y: ASSIGNED))
        {
            this._tools.Info(Prefix(request) + " is assigned to another user - standing off");

            return IssuePathDecision.Skipped(
                counter: HumanDrivenCounter,
                status: "assigned to another user - standing off"
            );
        }

        this._tools.Warn("Failed to read the assignees of " + Prefix(request) + SKIPPING);

        return IssuePathDecision.Skipped(counter: ErrorCounter, status: "failed to read issue assignees" + SKIPPING);
    }
}
