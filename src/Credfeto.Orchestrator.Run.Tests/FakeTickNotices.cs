using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// ITickNotices for the Blocked and item-check tests: each notice recorded as one line
internal sealed class FakeTickNotices : ITickNotices
{
    public List<string> Sent { get; } = [];

    public string RecordItemStatus(string itemType, string itemId, string itemRepo, string reason)
    {
        return "{}";
    }

    public string SerializeItemStatusLog(IReadOnlyList<string> entries)
    {
        return "[]";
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
        return this.AddAsync("work-item " + kind);
    }

    public ValueTask NoWorkAsync(
        string owner,
        TickCounters? counters,
        string itemsJson,
        CancellationToken cancellationToken
    )
    {
        return this.AddAsync("no-work");
    }

    public ValueTask LowDiskSpaceAsync(string owner, CancellationToken cancellationToken)
    {
        return this.AddAsync("low-disk-space");
    }

    public ValueTask PrioritiesUnreachableAsync(string owner, CancellationToken cancellationToken)
    {
        return this.AddAsync("priorities-unreachable");
    }

    public ValueTask BlockedItemAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string reason,
        CancellationToken cancellationToken
    )
    {
        return this.AddAsync("blocked " + itemType + " " + itemId + " " + reason);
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
        return this.AddAsync("slow-pull " + owner + " " + seconds + " " + baseline);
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
        return this.AddAsync("permission-denials");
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
        return this.AddAsync("session-stalled");
    }

    public ValueTask SessionDiedAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        return this.AddAsync("died " + fields[9] + " " + fields[10]);
    }

    private ValueTask AddAsync(string line)
    {
        this.Sent.Add(line);

        return ValueTask.CompletedTask;
    }
}
