using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The githubstatus.com read of the registry gate (slice 127 of 128 of #252): the status URL, the registry's components,
// and the impacts and statuses that count as serious
[DebuggerDisplay("Url={StatusEndpoint}")]
public sealed record WorkIncidentQuery(
    string StatusEndpoint,
    IReadOnlyList<string> Components,
    IReadOnlyList<string> SeriousImpacts,
    IReadOnlyList<string> OutageStatuses
);
