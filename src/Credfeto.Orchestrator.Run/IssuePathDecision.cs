using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// IssuePath's verdict for an Issue (slices 125 and 126 of 128 of #252): work it, with the fingerprint and idle advance it
// carries into oneshot's work block; skip it, with the counter oneshot adds one to and the status it records; or die,
// with die's message. Notice is the reason for the Discord blocked notice oneshot sends after a Blocked write, empty for
// none
[DebuggerDisplay("Verdict={Verdict} Counter={Counter}")]
public sealed record IssuePathDecision(
    string Verdict,
    string Fingerprint,
    bool IdleAdvance,
    string Counter,
    string Status,
    string Notice,
    string Message
)
{
    public static IssuePathDecision Worked(string fingerprint, bool idleAdvance)
    {
        return new(
            Verdict: IssuePath.Work,
            Fingerprint: fingerprint,
            IdleAdvance: idleAdvance,
            Counter: string.Empty,
            Status: string.Empty,
            Notice: string.Empty,
            Message: string.Empty
        );
    }

    public static IssuePathDecision Skipped(string counter, string status)
    {
        return Notified(counter: counter, status: status, notice: string.Empty);
    }

    public static IssuePathDecision Notified(string counter, string status, string notice)
    {
        return new(
            Verdict: IssuePath.Skip,
            Fingerprint: string.Empty,
            IdleAdvance: false,
            Counter: counter,
            Status: status,
            Notice: notice,
            Message: string.Empty
        );
    }

    public static IssuePathDecision Dies(string message)
    {
        return new(
            Verdict: IssuePath.Died,
            Fingerprint: string.Empty,
            IdleAdvance: false,
            Counter: string.Empty,
            Status: string.Empty,
            Notice: string.Empty,
            Message: message
        );
    }
}
