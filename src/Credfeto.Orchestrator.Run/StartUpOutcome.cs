using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// How the start-up checks ended: StopStatus is the status the run ends with when a check stopped it (1 for a check that
// died, 0 for the disk-space guard's skipped tick or a run lock another run holds), null when they all passed;
// CgroupParent is then the PODMAN_CGROUP_PARENT the cgroup leaf set (empty when it set none), which run exec hands to
// the oneshot it runs, and Locked whether the tool took the run lock on descriptor 9 and ran the daily digest (slice 114
// of ~122), which run exec tells that oneshot, with (slice 115 of ~122) Login, the GitHub login the GitHub steps after
// the lock resolved (empty when they could not), and WorkQueue (slice 116 of ~122) the descriptor of the work queue's answer
[DebuggerDisplay("StopStatus={StopStatus}, Locked={Locked}")]
public sealed record StartUpOutcome(int? StopStatus, ReadOnlyMemory<byte> CgroupParent, bool Locked)
{
    public ReadOnlyMemory<byte> Login { get; init; }

    // The descriptor holding the work queue's answer (slice 116 of ~122), which run exec hands to that oneshot; -1 for none
    public int WorkQueue { get; init; } = -1;

    // The number of items in the work queue's answer (slice 118 of ~123), over which run exec drives oneshot's loop
    public int ItemCount { get; init; }

    // The .env's settings the checks read (slice 128 of 128 of #252), for the tool's run tick
    public EnvSettings Settings { get; init; } = EnvSettings.None;

    // The work queue's answer records (slice 128 of 128 of #252), for the tool's run tick; none when it was not read
    public IReadOnlyList<byte[]> WorkQueueAnswer { get; init; } = [];

    public static StartUpOutcome Stopped(int status)
    {
        return new(StopStatus: status, CgroupParent: ReadOnlyMemory<byte>.Empty, Locked: false);
    }

    public static StartUpOutcome Passed(ReadOnlyMemory<byte> cgroupParent, bool locked)
    {
        return new(StopStatus: null, CgroupParent: cgroupParent, Locked: locked);
    }
}
