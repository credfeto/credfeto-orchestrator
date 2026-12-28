using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Records each notice as a line; an item status entry is "<type> <id> <repo>: <reason>" and the log joins them with "|"
internal sealed class FakeTickLoopNotices : ITickNotices
{
    public List<string> Calls { get; } = [];

    public TickCounters? NoWorkCounters { get; private set; }

    public string RecordItemStatus(string itemType, string itemId, string itemRepo, string reason)
    {
        return itemType + " " + itemId + " " + itemRepo + ": " + reason;
    }

    public string SerializeItemStatusLog(IReadOnlyList<string> entries)
    {
        return string.Join(separator: '|', values: entries);
    }

    public ValueTask WorkItemAsync(
        TickRepository repository,
        string kind,
        string itemType,
        string itemId,
        string title,
        string priority,
        string branch,
        string progress,
        string overall,
        string commentsJson,
        CancellationToken cancellationToken
    )
    {
        return this.AddAsync("work-item " + kind + " " + itemType + " " + itemId);
    }

    public ValueTask NoWorkAsync(
        string owner,
        TickCounters? counters,
        string itemsJson,
        CancellationToken cancellationToken
    )
    {
        this.NoWorkCounters = counters;

        return this.AddAsync("no-work " + owner + " " + (counters is null ? "none" : "counters") + " " + itemsJson);
    }

    public ValueTask LowDiskSpaceAsync(string owner, CancellationToken cancellationToken)
    {
        return this.AddAsync("low-disk " + owner);
    }

    public ValueTask PrioritiesUnreachableAsync(string owner, CancellationToken cancellationToken)
    {
        return this.AddAsync("priorities-unreachable " + owner);
    }

    public ValueTask BlockedItemAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string reason,
        CancellationToken cancellationToken
    )
    {
        return this.AddAsync("blocked " + itemType + " " + itemId + " " + repository.RepoFull);
    }

    public ValueTask BlockedIssueReplanningAsync(
        TickRepository repository,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        return this.AddAsync("replanning " + itemId);
    }

    public ValueTask SlowPullAsync(string owner, string seconds, string baseline, CancellationToken cancellationToken)
    {
        return this.AddAsync("slow-pull " + seconds);
    }

    public ValueTask PermissionDenialsAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string first,
        string second,
        CancellationToken cancellationToken
    )
    {
        return this.AddAsync("denials " + itemId);
    }

    public ValueTask SessionStalledAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string first,
        string second,
        string third,
        CancellationToken cancellationToken
    )
    {
        return this.AddAsync("stalled " + itemId);
    }

    public ValueTask SessionDiedAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        return this.AddAsync("died " + itemId);
    }

    private ValueTask AddAsync(string line)
    {
        this.Calls.Add(line);

        return ValueTask.CompletedTask;
    }
}
