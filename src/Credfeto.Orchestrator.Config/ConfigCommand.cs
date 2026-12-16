using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Config;

// One parsed config command: the query and the options it took (null when not given)
[DebuggerDisplay("Query={Query}")]
public sealed record ConfigCommand(string Query)
{
    public string? Path { get; init; }

    public string? Home { get; init; }

    public string Work { get; init; } = string.Empty;

    public string ConfigDirectory { get; init; } = string.Empty;

    public string Uid { get; init; } = string.Empty;

    public string? Owner { get; init; }

    public IReadOnlyList<string> Missing { get; init; } = [];

    public bool GhProxy { get; init; }
}
