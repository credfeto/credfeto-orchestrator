using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// A board whose discovery fails to convert the repositories listed, and whose plans are approved for the items listed
internal sealed class FakeTickLoopBoard : ITickBoard
{
    public HashSet<string> ConversionFails { get; } = [with(StringComparer.Ordinal)];

    public HashSet<string> Approved { get; } = [with(StringComparer.Ordinal)];

    public List<string> Calls { get; } = [];

    public TickBoardState State { get; } = new();

    public ValueTask DiscoverAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        this.Calls.Add("discover " + repository.RepoFull);
        this.State.ConversionFailed = this.ConversionFails.Contains(repository.RepoFull);

        return ValueTask.CompletedTask;
    }

    public ValueTask ReportMissingAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        this.Calls.Add("report-missing " + repository.RepoFull);

        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> PlanApprovedAsync(
        TickRepository repository,
        string itemRepo,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(this.Approved.Contains(itemRepo + "#" + itemId));
    }

    public ValueTask UpdateStatusAsync(
        TickRepository repository,
        string itemType,
        string number,
        string statusName,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("status " + itemType + " " + number + " " + statusName);

        return ValueTask.CompletedTask;
    }

    public ValueTask StartIssueIfUnsetAsync(
        TickRepository repository,
        string number,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("start-if-unset Issue " + number);

        return ValueTask.CompletedTask;
    }

    public ValueTask SyncPullRequestFromLinkedIssuesAsync(
        TickRepository repository,
        string pullRequest,
        bool firstTouch,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("sync " + pullRequest);

        return ValueTask.CompletedTask;
    }

    public ValueTask<string> SubstatusAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult("Unknown");
    }
}
