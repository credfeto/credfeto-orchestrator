using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman;

// Argument is the image for image-sha and image-exists, the container name for container-exists,
// container-running and has-container, and the Claude JSON result file for denials-summary, denied-command-names and the session result reads (result-*)
[DebuggerDisplay("Query={Query}, Argument={Argument}")]
public sealed record PodmanCommand(PodmanQuery Query, string Argument);
