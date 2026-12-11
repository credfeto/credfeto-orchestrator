using System.Diagnostics;

namespace Credfeto.Orchestrator.Agents.Tests;

// One case of the agents fixtures: what SSH_AUTH_SOCK names (Agent: missing, file, directory, stale, long-path or
// empty, or an agent sending the Reply bytes, as hex, length header included: reply, long-path-agent at the first 107
// bytes of a 120-byte path, at-name at a relative path starting with @, at-abstract on an abstract socket the @ path
// names),
// whether the tool answers or refuses it, and the status ssh_agent_key_state returned in bash (ssh-add -l's)
[DebuggerDisplay("Agent={Agent}, Tool={Tool}, Status={Status}")]
public sealed record AgentParityCase(string Agent, string Reply, string Tool, int Status);
