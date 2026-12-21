using System.Diagnostics;
using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// The two pipes of oneshot's per-item loop (slice 118 of ~123 of #252), all four ends this process's and close-on-exec,
// so no child gets them: the child oneshot opens ChildReads and ChildWrites again through this process's descriptor
// table (/proc/<this pid>/fd/<n>) for one round trip at a time, so nothing it runs inherits them, and a run that has
// ended leaves it nothing to open. The run writes its answers to ToChild and reads the requests from FromChild.
[DebuggerDisplay("ChildReads={ChildReads}, ChildWrites={ChildWrites}")]
public sealed record LoopChannel(int ChildReads, int ToChild, int FromChild, int ChildWrites)
{
    // ORCHESTRATOR_RUN_LOOP's value: the descriptor the child reads, a colon, the descriptor it writes
    public string Location =>
        this.ChildReads.ToString(CultureInfo.InvariantCulture)
        + ":"
        + this.ChildWrites.ToString(CultureInfo.InvariantCulture);
}
