namespace Credfeto.Orchestrator.Run;

// What run work-prepare works out for an item as it goes (slice 127 of 128 of #252), as main's locals and the run's
// caches held it: the merge state and branch, the dirty branch ensure_repo_current found, the registry gate's caches
// and the trusted logins read for the post-rebase fingerprint
public sealed class WorkPrepareState
{
    public WorkPrepareState(WorkPrepareRequest request)
    {
        this.IncidentState = request.IncidentState;
        this.IncidentName = request.IncidentName;
        this.ContainerRepository = request.ContainerRepository;
    }

    public string MergeState { get; set; } = string.Empty;

    public string Branch { get; set; } = string.Empty;

    public string Dirty { get; set; } = string.Empty;

    public string IncidentState { get; set; }

    public string IncidentName { get; set; }

    public string ContainerRepository { get; set; }

    public string FetchedTrustedLogins { get; set; } = string.Empty;
}
