using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The commands the rest of the pull-request path runs, found as bash finds them (slice 124 of ~128 of #252,
// PullRequestRest): the tool (webhooks are posted in this process since slice 132, the waiting notice's hash is computed in this process since slice 130, and jq,
// grep and sed run in it since slice 131)
[DebuggerDisplay("Command={Command}")]
internal sealed record RestPlan(byte[] Command);
