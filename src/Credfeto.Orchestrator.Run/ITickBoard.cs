using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

public interface ITickBoard
{
    TickBoardState State { get; }

    // discover_or_create_workflow_project: sets State (cached per repository; conversion of an old board included)
    ValueTask DiscoverAsync(TickRepository repository, CancellationToken cancellationToken);

    // report_missing_workflow_project (once per repository per run)
    ValueTask ReportMissingAsync(TickRepository repository, CancellationToken cancellationToken);

    // issue_plan_approved "<item repo>" "<id>": true when the plan is Approved on the board (cached per repo per tick),
    // the board is the one DiscoverAsync last found, never discovered here
    ValueTask<bool> PlanApprovedAsync(
        TickRepository repository,
        string itemRepo,
        string itemId,
        CancellationToken cancellationToken
    );

    // update_workflow_status <type> <number> <status name> (a no-op without a board)
    ValueTask UpdateStatusAsync(
        TickRepository repository,
        string itemType,
        string number,
        string statusName,
        CancellationToken cancellationToken
    );

    // An Issue's card is set to Not Started only when the board holds no status for it (no card, or a card with no
    // Status); a card at any status is left alone, and one that could not be read is never written (#2062)
    ValueTask StartIssueIfUnsetAsync(TickRepository repository, string number, CancellationToken cancellationToken);

    // sync_pr_workflow_status_from_linked_issues <pr> <first touch>
    ValueTask SyncPullRequestFromLinkedIssuesAsync(
        TickRepository repository,
        string pullRequest,
        bool firstTouch,
        CancellationToken cancellationToken
    );

    // board_substatus_for_item <type> <id>: the item's card status name, Unknown when the board does not know it
    // (notify_discord_work_item)
    ValueTask<string> SubstatusAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        CancellationToken cancellationToken
    );
}
