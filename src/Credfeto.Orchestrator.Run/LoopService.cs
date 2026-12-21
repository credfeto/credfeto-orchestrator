using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What the run waits on while its child runs, besides the child (slice 118 of ~123): the loop's channel and skeleton.
// Stopped once the run has stopped answering and closed the channel's ToChild end.
[DebuggerDisplay("Channel={Channel}, Stopped={Stopped}")]
public sealed class LoopService
{
    public LoopService(LoopChannel channel, LoopSkeleton skeleton)
    {
        this.Channel = channel;
        this.Skeleton = skeleton;
    }

    public LoopChannel Channel { get; }

    public LoopSkeleton Skeleton { get; }

    public bool Stopped { get; set; }
}
