using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// An Issue's Not Started write before its session (#2062): only over no status. The board listing's status for the
// Issue answers first; on a miss its own card is read afresh, so a card at a status the cached options do not name is
// left alone too, and a card that cannot be read is never written
public sealed partial class TickWorkflowBoard
{
    private const string NOT_STARTED = "Not Started";

    public ValueTask StartIssueIfUnsetAsync(
        TickRepository repository,
        string number,
        CancellationToken cancellationToken
    )
    {
        this.SetNotStartedOverNoStatus(repository: repository, number: number);

        return ValueTask.CompletedTask;
    }

    private void SetNotStartedOverNoStatus(TickRepository repository, string number)
    {
        if (this.State.ProjectId.Length == 0)
        {
            return;
        }

        string? status = this.IssueStatus(repository: repository, number: number);

        if (status is null)
        {
            string message =
                $"Workflow: could not read Issue #{number}'s card - leaving its board status unchanged this tick";
            this._tools.Info(message);

            return;
        }

        if (status.Length == 0)
        {
            this.WriteStatus(repository: repository, itemType: ISSUE, number: number, statusName: NOT_STARTED);
        }
    }

    // The Issue's Status name, empty when it has no card or a card with no Status, null when it cannot be read
    private string? IssueStatus(TickRepository repository, string number)
    {
        this.FetchItemStatuses(repository);
        string key = repository.RepoFull + "/" + number;
        string? listed = this.State.ItemStatusOptionId.TryGetValue(key: key, value: out string? optionId)
            ? this.OptionName(optionId)
            : null;

        if (listed is not null)
        {
            return listed;
        }

        (string presence, string status) = this.CardStatus(repository: repository, itemType: ISSUE, itemId: number);

        return StringComparer.Ordinal.Equals(x: presence, y: UNKNOWN) ? null : status;
    }
}
