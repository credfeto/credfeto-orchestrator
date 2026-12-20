namespace Credfeto.Orchestrator.Run;

// NoticeDedup's answer: send the notice, skip it (sent within the hour), or skip it because bash's arithmetic failed on
// the recorded time, which ended oneshot's main
public enum NoticeDecision
{
    Send,
    Suppressed,
    Ended,
}
