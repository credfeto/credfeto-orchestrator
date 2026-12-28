using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What enrich_substatus_with_round_progress reads for a work-item notice: the item, its raw sub-status, the pull
// request's branch and the comments JSON the caller already had (empty for none)
[DebuggerDisplay("Item={ItemId}, Substatus={Substatus}")]
internal sealed record TickRoundRequest(
    TickRepository Repository,
    string ItemId,
    string Substatus,
    string Branch,
    string CommentsJson
);
