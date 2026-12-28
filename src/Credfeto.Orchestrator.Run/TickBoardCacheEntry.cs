using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One repository's discovered board as lib/workflow-board's in-memory _WF_CACHE held it: the project, its Status field
// and the Status options by name
[DebuggerDisplay("ProjectId={ProjectId}, StatusFieldId={StatusFieldId}")]
internal sealed record TickBoardCacheEntry(
    string ProjectId,
    string StatusFieldId,
    IReadOnlyList<KeyValuePair<string, string>> Options
);
