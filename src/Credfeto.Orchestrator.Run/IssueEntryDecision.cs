using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The entry's verdict for an Issue with no bot-driven pull request (slice 127 of 128 of #252): the Issue path's own
// decision (Path), with what oneshot's later lines read once the Issue is worked (its state and title as
// read_issue_fields gave them, the trusted logins and the board's at-or-past-Approved answer), the trusted logins the
// entry fetched for the shell to cache (empty when it fetched none), and the steps oneshot still takes itself after the
// answer: the Discord notice of a Blocked Issue re-planned, the Discord blocked notice with no reason, and whether the
// Issue reached the board step (where a repository whose Workflow board could not be made is reported)
[DebuggerDisplay("Verdict={Path.Verdict} Counter={Path.Counter}")]
public sealed record IssueEntryDecision(
    IssuePathDecision Path,
    string State,
    string Title,
    string TrustedLogins,
    string FetchedTrustedLogins,
    string PlanApprovedOrLater,
    bool Replanning,
    bool BlockedNotice,
    bool BoardReached
)
{
    // A verdict taken before the Issue's fields were read
    public static IssueEntryDecision Early(IssuePathDecision path)
    {
        return new(
            Path: path,
            State: string.Empty,
            Title: string.Empty,
            TrustedLogins: string.Empty,
            FetchedTrustedLogins: string.Empty,
            PlanApprovedOrLater: string.Empty,
            Replanning: false,
            BlockedNotice: false,
            BoardReached: false
        );
    }
}
