using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

[DebuggerDisplay("TickRunState")]
public sealed class TickRunState
{
    public bool ImagePulledThisRun { get; set; }
    public string AgentContainerMemory { get; set; } = "";
    public string PodmanCgroupParent { get; set; } = "";
    public string GhMe { get; set; } = "";
    public string TrustedLoginsJson { get; set; } = "";
    public Dictionary<string, string> ContainerRepositoryCache { get; } = [with(System.StringComparer.Ordinal)];
    public string GitHubPackagesIncidentState { get; set; } = "";
    public string GitHubPackagesIncidentName { get; set; } = "";
    public HashSet<string> ReportedRateLimited { get; } = [with(System.StringComparer.Ordinal)];
    public string PrInvocationTotal { get; set; } = "0";
    public string PrInvocationIdle { get; set; } = "0";
    public string IssueInvocationTotal { get; set; } = "0";
    public string IssueInvocationIdle { get; set; } = "0";
}
