using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What the run's pull request read (PullRequestRead) read last when its verdict was open (slice 120 of ~127 of #252):
// the pull request's number and repository as the child sent them, and whether the tool's fields say it carries
// Blocked (the eleventh field, true), which the Blocked step (PullRequestBlocked) decides from, and the pull request's
// JSON as main's pr_json held it, which the Blocked side (PullRequestBlockedSide, slice 121 of ~128) reads, and every
// field the tool's read printed, as read_pr_fields took them, which the rest of the path (PullRequestRest, slice 124 of
// ~128) reads
[DebuggerDisplay("Blocked={Blocked}")]
public sealed record PullRequestOpenRead(
    ReadOnlyMemory<byte> Number,
    ReadOnlyMemory<byte> Repository,
    bool Blocked,
    ReadOnlyMemory<byte> Json,
    IReadOnlyList<ReadOnlyMemory<byte>> Fields
);
