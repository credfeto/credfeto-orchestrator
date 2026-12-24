using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The part of the cfwf MCP server's pr_checks result in its required-only mode the read uses; every other property is
// ignored
[DebuggerDisplay("Checks={Checks}")]
internal sealed record BranchRequiredChecksResult(IReadOnlyList<string?>? Checks);
