using System.Diagnostics;

namespace Credfeto.Orchestrator.Git;

// Repository is the directory git runs in (git -C); Name is the branch for checkout-branch and
// checkout-tracking-branch; Value is the URL for reset-origin-remote, the upstream for rebase-onto and the branch to
// fall back to for checkout-tracking-branch
[DebuggerDisplay("Write={Write}, Repository={Repository}, Name={Name}, Value={Value}")]
public sealed record GitWriteCommand(GitWrite Write, string Repository, string Name, string Value, GitWriteFlags Flags);
