using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// A step's answer (slice 127 of 128 of #252): its tally, the verdict, the step's values (null ones written empty) and
// the message
[DebuggerDisplay("Verdict={Verdict}")]
public sealed record WorkAnswer(WorkTally Tally, string Verdict, IReadOnlyList<string> Values, string Message)
{
    public byte[] Bytes()
    {
        return this.Tally.Bytes(this);
    }
}
