using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// run check|exec: Oneshot and Arguments index the command line's arguments (Arguments is where the arguments after "--"
// start), whose bytes the runner reads from /proc/self/cmdline; the rest is the process state the .NET runtime changes
// at start-up, as bash had it: the ignored and blocked signals (SigIgn and SigBlk of /proc/self/status, bit n - 1 for
// signal n) and the soft open-files limit (ulimit -Sn; ulong.MaxValue is unlimited). StartUp, when --start-up was
// given, indexes the values the start-up checks take. Child (--child, slice 117 of ~123) makes run exec start oneshot
// as its child and wait for it, instead of replacing itself with it. Loop (--loop, slice 118 of ~123) makes it drive
// that child's per-item loop over the work queue (LoopSkeleton). PrRead (--pr-read, slice 119 of ~126) makes it read a
// pull request item's pull request for that loop when the child asks (PullRequestRead). PrBlocked (--pr-blocked, slice
// 120 of ~127) makes it also take the Blocked step of a pull request it read (PullRequestBlocked). PrBlockedSide
// (--pr-blocked-side, slice 121 of ~128) makes it also take the Blocked side of a pull request whose Blocked step it
// found Blocked (PullRequestBlockedSide). PrBlockedNotice (--pr-blocked-notice, slice 122 of ~128) makes it also take
// the Discord blocked notice of a pull request whose Blocked side it left Blocked (PullRequestBlockedNotice).
// PrStandOff (--pr-standoff, slice 123 of ~132) makes it also take the stand-off check of a pull request whose Blocked step it
// answered unblocked (PullRequestStandOff). PrRest (--pr-rest, slice 124 of ~128) makes it also take the rest of the
// direct pull-request path of a pull request whose stand-off check it answered none (PullRequestRest).
[DebuggerDisplay("Query={Query}")]
public sealed record RunCommand(
    string Query,
    int Oneshot,
    int Arguments,
    ulong IgnoredSignals,
    ulong BlockedSignals,
    ulong OpenFiles,
    StartUpOptions? StartUp
)
{
    public bool Child { get; init; }

    public bool Loop { get; init; }

    public bool PrRead { get; init; }

    public bool PrBlocked { get; init; }

    public bool PrBlockedSide { get; init; }

    public bool PrBlockedNotice { get; init; }

    public bool PrStandOff { get; init; }

    public bool PrRest { get; init; }

    // --issue-path (slice 125 of 128): the loop also takes an Issue's path from its fingerprint on (IssuePath)
    public bool IssuePath { get; init; }
}
