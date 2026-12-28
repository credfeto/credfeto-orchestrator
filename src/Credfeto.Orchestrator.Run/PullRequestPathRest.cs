using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The rest of a pull request's path for PullRequestPath (slice 127 of 128 of #252): PullRequestRest's verdict, its
// detail (died's reason, the merge state of an idle-exhausted-merge-state block) and the records of main's locals and
// caches it handed back, null when it refused
[DebuggerDisplay("Verdict={Verdict} Detail={Detail}")]
public sealed record PullRequestPathRest(string Verdict, string Detail, ReadOnlyMemory<byte>? Records);
