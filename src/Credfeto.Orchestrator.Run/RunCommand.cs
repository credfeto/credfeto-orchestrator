using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// run check|exec: Oneshot and Arguments index the command line's arguments (Arguments is where the arguments after "--"
// start), whose bytes the runner reads from /proc/self/cmdline; the rest is the process state the .NET runtime changes
// at start-up, as bash had it: the ignored and blocked signals (SigIgn and SigBlk of /proc/self/status, bit n - 1 for
// signal n) and the soft open-files limit (ulimit -Sn; ulong.MaxValue is unlimited). StartUp, when --start-up was
// given, indexes the values the start-up checks take.
[DebuggerDisplay("Query={Query}")]
public sealed record RunCommand(
    string Query,
    int Oneshot,
    int Arguments,
    ulong IgnoredSignals,
    ulong BlockedSignals,
    ulong OpenFiles,
    StartUpOptions? StartUp
);
