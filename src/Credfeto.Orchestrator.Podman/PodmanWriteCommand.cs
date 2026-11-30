using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman;

// Target is the container for remove-container and the image for pull-image (empty for prune-images); HideOutput
// throws podman's stdout and stderr away (bash's > /dev/null 2>&1), and DryRun only logs the podman command
[DebuggerDisplay("Write={Write}, Target={Target}, HideOutput={HideOutput}, DryRun={DryRun}")]
public sealed record PodmanWriteCommand(PodmanWrite Write, string Target, bool HideOutput, bool DryRun);
