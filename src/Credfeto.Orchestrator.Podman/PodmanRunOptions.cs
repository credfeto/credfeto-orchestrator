using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman;

// run-container's options: Timeout and KillAfter are timeout's duration and --kill-after value, passed on as given;
// LoggedArguments is how many of the podman arguments (from the first) a dry run may show; StatusFile is where the
// tool writes "started" before it starts timeout and timeout's status after it (empty in a dry run, which needs none)
[DebuggerDisplay("Timeout={Timeout}, KillAfter={KillAfter}, LoggedArguments={LoggedArguments}")]
public sealed record PodmanRunOptions(string Timeout, string KillAfter, int LoggedArguments, string StatusFile);
