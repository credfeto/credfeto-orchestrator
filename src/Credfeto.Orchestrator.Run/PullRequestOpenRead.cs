using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What the run's pull request read (PullRequestRead) read last when its verdict was open (slice 120 of ~127 of #252):
// the pull request's number and repository as the child sent them, and whether the tool's fields say it carries
// Blocked (the eleventh field, true), which the Blocked step (PullRequestBlocked) decides from
[DebuggerDisplay("Blocked={Blocked}")]
public sealed record PullRequestOpenRead(ReadOnlyMemory<byte> Number, ReadOnlyMemory<byte> Repository, bool Blocked);
