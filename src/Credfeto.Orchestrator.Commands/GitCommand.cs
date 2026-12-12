using System.Diagnostics;

namespace Credfeto.Orchestrator.Commands;

// Repository is the directory git runs in (git -C, so empty means the current directory); Name is the branch for
// origin-branch-exists, the ref for commits-behind, the issue number for stale-issue-branch and the prefix for
// autostashes-beyond-keep, whose keep is Keep. Ctype and Collate are the caller's locale names for those two (null
// when not given; Collate defaults to Ctype)
[DebuggerDisplay("Query={Query}, Repository={Repository}, Name={Name}, Ctype={Ctype}")]
public sealed record GitCommand(
    GitQuery Query,
    string Repository,
    string Name = "",
    string Upstream = "",
    string Keep = "",
    string? Ctype = null,
    string? Collate = null
);
