using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The commands the rest of the pull-request path runs, found as bash finds them (slice 124 of ~128 of #252,
// PullRequestRest): the tool, jq, gh, date, cat, rm, mkdir, mktemp, sleep, grep, awk, the hash command hash_sha256
// picks (sha256sum, or shasum when command -v finds no sha256sum; HashName its name) and curl
[DebuggerDisplay("Command={Command}")]
internal sealed record RestPlan(
    byte[] Command,
    byte[] Jq,
    byte[] GitHub,
    byte[] Date,
    byte[] Cat,
    byte[] Remove,
    byte[] MakeDirectory,
    byte[] MakeTemporary,
    byte[] Sleep,
    byte[] Grep,
    byte[] Awk,
    byte[] Hash,
    string HashName,
    byte[] Curl
);
