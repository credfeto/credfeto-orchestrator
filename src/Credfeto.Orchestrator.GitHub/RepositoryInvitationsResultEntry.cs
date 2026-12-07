using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The inviter, permission and date are not read: fetch_owner_repo_invitations prints only the id, the repository and
// whether the invitation has expired
[DebuggerDisplay("{Id}: {Repository}, Expired={Expired}")]
internal sealed record RepositoryInvitationsResultEntry(string? Id, string? Repository, bool? Expired);
