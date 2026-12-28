using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Predicates;

namespace Credfeto.Orchestrator.Run;

// notify_discord_blocked_item (lib/discord): once per Blocked spell (the item's .blocked marker, which the paths clear
// once the item is seen unblocked), the item's title, labels and comments read from gh, its priority from its labels
// (priority_for_labels, LabelReads), its card's sub-status from the board, and the reason given or else the item's last
// comment. The marker is written after the post, whether or not a target took it
public sealed partial class TickNotices
{
    private const int TITLE_LENGTH = 240;

    private const int FIELD_LENGTH = 900;

    public async ValueTask BlockedItemAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string reason,
        CancellationToken cancellationToken
    )
    {
        string webhooks = this._webhooks.For(
            StringComparer.Ordinal.Equals(x: itemType, y: "PullRequest")
                ? TickWebhook.BlockedPullRequest
                : TickWebhook.BlockedIssue
        );
        string marker = repository.SessionBaseDir + "/" + itemType + "_" + itemId + ".blocked";

        if (webhooks.Length == 0 || this._tools.IsFile(marker))
        {
            return;
        }

        TickToolOutput view = await this._tools.CommandAsync(
            program: "gh",
            arguments:
            [
                TickBlocked.Noun(itemType),
                "view",
                itemId,
                "--repo",
                repository.RepoFull,
                "--json",
                "title,labels,comments",
            ],
            cancellationToken: cancellationToken
        );
        string json = view.Output;
        string title = TickDiscord.ItemField(field: "title", json: json);
        string labels = TickDiscord.ItemField(field: "labels", json: json);
        string why = reason.Length > 0 ? reason : TickDiscord.ItemField(field: "last-comment-body", json: json);
        string substatus = await this._board.SubstatusAsync(
            repository: repository,
            itemType: itemType,
            itemId: itemId,
            cancellationToken
        );
        string? payload = BlockedPayload(
            repository: repository,
            item: (itemType, itemId),
            title: title,
            labels: labels,
            substatus: substatus,
            why: why
        );

        if (payload is null)
        {
            await this.WarnAsync(
                "Discord: failed to build blocked payload for " + itemType + " #" + itemId,
                cancellationToken
            );

            return;
        }

        _ = await this._webhooks.PostAsync(payload: payload, urlList: webhooks, cancellationToken: cancellationToken);
        _ = this._tools.WriteText(path: marker, content: "blocked\n");
    }

    private static string? BlockedPayload(
        TickRepository repository,
        (string Type, string Id) item,
        string title,
        string labels,
        string substatus,
        string why
    )
    {
        return TickDiscord.Payload(
            kind: "blocked-item",
            options:
            [
                TickDiscord.Option(
                    "title",
                    "Blocked: "
                        + TickDiscord.Slice(
                            text: title.Length > 0 ? title : item.Type + " #" + item.Id,
                            length: TITLE_LENGTH
                        )
                ),
                TickDiscord.Option("url", Url(repository: repository, itemType: item.Type, itemId: item.Id)),
                TickDiscord.Option("repository", repository.RepoFull),
                TickDiscord.Option("type", item.Type),
                TickDiscord.Option(
                    "priority",
                    LabelReads.PriorityForLabels(labels.Length > 0 ? labels : "[]").TrimEnd('\n')
                ),
                TickDiscord.Option("substatus", substatus),
                TickDiscord.Option(
                    "reason",
                    TickDiscord.Slice(text: why.Length > 0 ? why : NO_REASON, length: FIELD_LENGTH)
                ),
            ]
        );
    }
}
