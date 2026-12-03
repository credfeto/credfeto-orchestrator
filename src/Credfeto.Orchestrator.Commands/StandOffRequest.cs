using System.Diagnostics;

namespace Credfeto.Orchestrator.Commands;

// discovery standoff-candidates' options: the Issue number (--issue), the bot's login (--me), the PR create bot's login
// (--creator) and the trusted logins as the JSON array get_trusted_logins prints (--trusted)
[DebuggerDisplay("Issue={Issue}, Me={Me}, Creator={Creator}")]
public sealed record StandOffRequest(string Issue, string Me, string Creator, string Trusted);
