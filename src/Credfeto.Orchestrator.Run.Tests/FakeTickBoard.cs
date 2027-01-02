using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// ITickBoard for the notice tests: only the sub-status is read, from a dictionary keyed by item id
internal sealed class FakeTickBoard : ITickBoard
{
    public Dictionary<string, string> Substatuses { get; } = [with(System.StringComparer.Ordinal)];

    public TickBoardState State { get; } = new();

    public ValueTask DiscoverAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask ReportMissingAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> PlanApprovedAsync(
        TickRepository repository,
        string itemRepo,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(false);
    }

    public ValueTask UpdateStatusAsync(
        TickRepository repository,
        string itemType,
        string number,
        string statusName,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask StartIssueIfUnsetAsync(
        TickRepository repository,
        string number,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask SyncPullRequestFromLinkedIssuesAsync(
        TickRepository repository,
        string pullRequest,
        bool firstTouch,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask<string> SubstatusAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(
            this.Substatuses.TryGetValue(key: itemId, value: out string? name) ? name : "Unknown"
        );
    }
}
