using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// A GitHub read or write of the tick: the tool's github-api with gh's arguments, stdin /dev/null and stderr thrown away
// as the gh it replaces ran, the cfwf MCP URL assigned for the writes it routes through MCP
public static class TickGitHub
{
    public static TickToolCall Call(IReadOnlyList<string> arguments)
    {
        return new(["github-api", .. arguments]) { Quiet = true, WithMcp = true };
    }
}
