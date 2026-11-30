using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman;

// Name is the container for remove-container; HideOutput throws podman's stdout and stderr away (bash's
// > /dev/null 2>&1), and DryRun only logs the podman command
[DebuggerDisplay("Write={Write}, Name={Name}, HideOutput={HideOutput}, DryRun={DryRun}")]
public sealed record PodmanWriteCommand(PodmanWrite Write, string Name, bool HideOutput, bool DryRun);
