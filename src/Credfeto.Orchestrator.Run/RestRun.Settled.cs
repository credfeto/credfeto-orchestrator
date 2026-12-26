using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// RestRun's line builder for the settled and idle-budget lines (slice 124 of ~128 of #252, RestSettled, RestIdle)
internal sealed partial class RestRun
{
    // "PR #<number> in <repository>" and the parts, as main's info and warn lines print the values bash holds
    public byte[] PullRequestLine(params byte[][] parts)
    {
        List<byte> line = [.. "PR #"u8, .. this.Request.Number.Span, .. " in "u8, .. this.Request.Repository.Span];

        foreach (byte[] part in parts)
        {
            line.AddRange(part);
        }

        return [.. line];
    }
}
