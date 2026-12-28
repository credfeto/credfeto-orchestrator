using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

public interface ITickNotices
{
    // record_item_status: one entry of the no-work breakdown (compact JSON object)
    string RecordItemStatus(string itemType, string itemId, string itemRepo, string reason);

    // serialize_item_status_log
    string SerializeItemStatusLog(IReadOnlyList<string> entries);

    // notify_discord_work_item start|resume|waiting <type> <id> <title> <priority> <branch> <progress> <overall> <comments json>
    ValueTask WorkItemAsync(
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
    );

    // notify_discord_no_work <owner> <counters> <items json>; counters null for the empty-queue call (bash passed "")
    ValueTask NoWorkAsync(string owner, TickCounters? counters, string itemsJson, CancellationToken cancellationToken);

    ValueTask LowDiskSpaceAsync(string owner, CancellationToken cancellationToken);

    ValueTask PrioritiesUnreachableAsync(string owner, CancellationToken cancellationToken);

    // notify_discord_blocked_item <type> <id> [reason]
    ValueTask BlockedItemAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string reason,
        CancellationToken cancellationToken
    );

    ValueTask BlockedIssueReplanningAsync(
        TickRepository repository,
        string itemId,
        CancellationToken cancellationToken
    );

    // After run session: notify_discord_slow_pull, _permission_denials, _session_stalled, and session_died_notice's
    // claude-error / rate-limited / pull-failed / host-health notices (fields = run session's 21 answer fields)
    ValueTask SlowPullAsync(string owner, string seconds, string baseline, CancellationToken cancellationToken);

    ValueTask PermissionDenialsAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string first,
        string second,
        CancellationToken cancellationToken
    );

    ValueTask SessionStalledAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string first,
        string second,
        string third,
        CancellationToken cancellationToken
    );

    ValueTask SessionDiedAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    );
}
