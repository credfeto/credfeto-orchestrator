using System.Diagnostics;

namespace Credfeto.Orchestrator.Commands;

// discovery pr-standoff's options: the bot's login (--me), its commit email (--email), the PR create bot's login
// (--creator) and the trusted users as trusted_users_from prints them (--trusted-users), null when the option is
// missing because that read failed, which an empty value is not
[DebuggerDisplay("Me={Me}, Creator={Creator}")]
public sealed record PrStandOffRequest(string Me, string Email, string Creator, string? TrustedUsers);
