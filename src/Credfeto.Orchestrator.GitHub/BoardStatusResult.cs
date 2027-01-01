using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The part of the cfwf MCP server's workflow_status_check result the read uses: Found, Unset or NotOnBoard, and the
// Status name when found
[DebuggerDisplay("Outcome={Outcome}, State={State}")]
internal sealed record BoardStatusResult(string? Outcome, string? State);
