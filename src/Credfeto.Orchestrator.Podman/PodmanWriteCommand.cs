using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman;

// Target is the container for remove-container, the image for pull-image and the secret for create-secret (empty for
// prune-images and remove-secrets); Names holds every secret remove-secrets removes, in the order given (empty for the
// other writes); HideOutput throws podman's stdout and stderr away (bash's > /dev/null 2>&1), and DryRun only logs the
// podman command; Run holds run-container's options (null for the other writes)
[DebuggerDisplay("Write={Write}, Target={Target}, HideOutput={HideOutput}, DryRun={DryRun}")]
public sealed record PodmanWriteCommand(PodmanWrite Write, string Target, bool HideOutput, bool DryRun)
{
    public IReadOnlyList<string> Names { get; init; } = [];

    public PodmanRunOptions? Run { get; init; }
}
