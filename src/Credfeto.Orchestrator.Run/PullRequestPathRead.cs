using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// A pull request's read for PullRequestPath (slice 127 of 128 of #252): PullRequestRead's verdict (fetch-failed,
// fields-failed, closed, open or refused) and, for open, what it read
[DebuggerDisplay("Verdict={Verdict}")]
public sealed record PullRequestPathRead(string Verdict, PullRequestOpenRead? Open);
