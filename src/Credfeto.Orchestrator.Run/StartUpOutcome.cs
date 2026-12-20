using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// How the start-up checks ended: StopStatus is the status the run ends with when a check stopped it (1 for a check that
// died, 0 for the disk-space guard's skipped tick), null when they all passed; CgroupParent is then the
// PODMAN_CGROUP_PARENT the cgroup leaf set (empty when it set none), which run exec hands to the oneshot it runs
[DebuggerDisplay("StopStatus={StopStatus}")]
public sealed record StartUpOutcome(int? StopStatus, ReadOnlyMemory<byte> CgroupParent)
{
    public static StartUpOutcome Stopped(int status)
    {
        return new(StopStatus: status, CgroupParent: ReadOnlyMemory<byte>.Empty);
    }

    public static StartUpOutcome Passed(ReadOnlyMemory<byte> cgroupParent)
    {
        return new(StopStatus: null, CgroupParent: cgroupParent);
    }
}
