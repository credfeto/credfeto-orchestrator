using System.Text;

namespace Credfeto.Orchestrator.Run;

// The answer oneshot reads (slices 126 and 127 of 128 of #252): "issue", then the verdict, the fingerprint, 1 for an idle
// advance (else 0), the counter, the status, the notice's reason and die's message; then the entry's: the Issue's
// state and title, the trusted logins, those fetched for the shell to cache, the board's at-or-past-Approved answer,
// and 1 (else 0) for the re-plan notice, the blocked notice with no reason and the board step reached; each NUL-ended
public sealed partial class IssuePath
{
    public static byte[] Answer(IssueEntryDecision entry)
    {
        IssuePathDecision decision = entry.Path;
        string answer = string.Join(
            separator: '\0',
            "issue",
            decision.Verdict,
            decision.Fingerprint,
            Flag(decision.IdleAdvance),
            decision.Counter,
            decision.Status,
            decision.Notice,
            decision.Message,
            entry.State,
            entry.Title,
            entry.TrustedLogins,
            entry.FetchedTrustedLogins,
            entry.PlanApprovedOrLater,
            Flag(entry.Replanning),
            Flag(entry.BlockedNotice),
            Flag(entry.BoardReached)
        );

        return Encoding.UTF8.GetBytes(answer + "\0");
    }

    private static string Flag(bool value)
    {
        return value ? "1" : "0";
    }
}
