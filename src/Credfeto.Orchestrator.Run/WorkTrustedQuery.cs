using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// get_trusted_logins' read (slice 127 of 128 of #252): the whitelist, the pull request creator, the trusted Apps and
// the collaborators read's retries
[DebuggerDisplay("Creator={Creator}")]
public sealed record WorkTrustedQuery(string Whitelist, string Creator, string Apps, WorkRetry Retry);
