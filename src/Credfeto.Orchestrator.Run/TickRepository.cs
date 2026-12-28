using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

[DebuggerDisplay("TickRepository")]
public sealed record TickRepository(
    string Owner,
    string Repo,
    string RepoFull,
    string RepoWorkDir,
    string RulesDir,
    string SessionBaseDir,
    string ClaudeStateDir,
    string OrchestratorCacheDir
);
