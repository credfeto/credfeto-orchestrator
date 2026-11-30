using System.Diagnostics;

namespace Credfeto.Orchestrator.Git;

// Repository is the directory git runs in (git -C), or for clone the directory it clones into; Name is the branch for
// checkout-branch and checkout-tracking-branch; Value is the URL for reset-origin-remote and clone, the upstream for
// rebase-onto, the branch to fall back to for checkout-tracking-branch, the message for stash-push and the stash for
// stash-drop
[DebuggerDisplay("Write={Write}, Repository={Repository}, Name={Name}, Value={Value}")]
public sealed record GitWriteCommand(GitWrite Write, string Repository, string Name, string Value, GitWriteFlags Flags);
