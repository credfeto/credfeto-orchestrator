using System.Text;

namespace Credfeto.Orchestrator.Run;

// The answer oneshot reads (slice 126 of 128 of #252): "issue", then the verdict, the fingerprint, 1 for an idle
// advance (else 0), the counter, the status, the notice's reason and die's message, each NUL-ended
public sealed partial class IssuePath
{
    public static byte[] Answer(IssuePathDecision decision)
    {
        string idleAdvance = decision.IdleAdvance ? "1" : "0";
        string answer = string.Join(
            separator: '\0',
            "issue",
            decision.Verdict,
            decision.Fingerprint,
            idleAdvance,
            decision.Counter,
            decision.Status,
            decision.Notice,
            decision.Message
        );

        return Encoding.UTF8.GetBytes(answer + "\0");
    }
}
