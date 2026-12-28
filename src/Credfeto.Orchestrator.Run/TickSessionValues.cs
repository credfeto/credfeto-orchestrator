using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The values session_for_item worked out before its request
[DebuggerDisplay("{Repository}")]
internal sealed record TickSessionValues(
    TickItem Item,
    TickRepository Repository,
    string OwnerToken,
    string TrustedUsers,
    string FingerprintTrusted,
    string PlanApproved,
    string PullRequestHead
);
