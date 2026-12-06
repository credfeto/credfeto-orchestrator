using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The part of the cfwf MCP server's repo_invitation_list result the read uses; every other property is ignored
[DebuggerDisplay("Invitations={Invitations}")]
internal sealed record RepositoryInvitationsResult(IReadOnlyList<RepositoryInvitationsResultEntry?>? Invitations);
