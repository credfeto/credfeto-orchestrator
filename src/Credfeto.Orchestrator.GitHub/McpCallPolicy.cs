using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// How hard McpToolCaller tries: how many times a call is made in all, the wait before each retry (multiplied by the
// number of attempts made so far) and how long the server has to answer the MCP initialisation
[DebuggerDisplay("{Attempts} attempts, {RetryDelay} apart, initialisation within {InitializationTimeout}")]
public sealed record McpCallPolicy(int Attempts, TimeSpan RetryDelay, TimeSpan InitializationTimeout)
{
    public static McpCallPolicy Default { get; } =
        new(Attempts: 3, RetryDelay: TimeSpan.FromSeconds(1), InitializationTimeout: TimeSpan.FromSeconds(30));
}
