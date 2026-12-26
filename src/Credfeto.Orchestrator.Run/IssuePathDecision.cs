using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// IssuePath's verdict for an Issue (slice 125 of 128 of #252), with the fingerprint and idle advance a worked Issue
// carries into oneshot's work block, and the line to log and status to record for one that is skipped
[DebuggerDisplay("Verdict={Verdict}")]
public sealed record IssuePathDecision(
    string Verdict,
    string Fingerprint,
    bool IdleAdvance,
    string Message,
    string Status
)
{
    public static IssuePathDecision Refuse { get; } =
        new(
            Verdict: IssuePath.Refused,
            Fingerprint: string.Empty,
            IdleAdvance: false,
            Message: string.Empty,
            Status: string.Empty
        );
}
