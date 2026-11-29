using System.Diagnostics;

namespace Credfeto.Orchestrator.Git;

// The write's switches: Force is checkout-branch's --force (checkout -f), HideErrors throws git's stderr away (bash's
// 2> /dev/null), AbortOnFailure is rebase-onto's --abort-on-failure, and DryRun only logs the git commands
[DebuggerDisplay("Force={Force}, HideErrors={HideErrors}, AbortOnFailure={AbortOnFailure}, DryRun={DryRun}")]
public sealed record GitWriteFlags(bool Force, bool HideErrors, bool AbortOnFailure, bool DryRun);
