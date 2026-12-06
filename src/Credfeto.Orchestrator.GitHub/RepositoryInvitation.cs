using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// One repository invitation the token's account holds, as fetch_owner_repo_invitations prints it: its id, the
// repository (owner/name) and whether it has expired
[DebuggerDisplay("{Id}: {Repository}, Expired={Expired}")]
public sealed record RepositoryInvitation(string Id, string Repository, bool Expired);
