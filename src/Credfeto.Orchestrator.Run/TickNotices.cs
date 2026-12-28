using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/discord's notices the tick sent from bash (slice 128 of 128 of #252), each silent without its webhook and only
// warning when building or posting fails: the payloads and texts from the Discord library in this process, the webhook
// choice, post and dedup files as TickWebhooks gives them, the board's sub-status from ITickBoard
public sealed partial class TickNotices : ITickNotices
{
    private const string NO_REASON =
        "No reason found in the automation's own comments - check the item's labels and comment history on GitHub.";

    private readonly ITickBoard _board;
    private readonly TickSettings _settings;
    private readonly ITickTools _tools;
    private readonly TickWebhooks _webhooks;

    public TickNotices(TickSettings settings, ITickBoard board, ITickTools tools)
    {
        this._settings = settings;
        this._board = board;
        this._tools = tools;
        this._webhooks = new(settings: settings, tools: tools);
    }

    // record_item_status: {"type","id","repo","reason"} as compact JSON
    public string RecordItemStatus(string itemType, string itemId, string itemRepo, string reason)
    {
        return TickDiscord.Text(
            name: "item-status",
            options:
            [
                TickDiscord.Option("type", itemType),
                TickDiscord.Option("id", itemId),
                TickDiscord.Option("repo", itemRepo),
                TickDiscord.Option("reason", reason),
            ],
            input: null
        ) ?? string.Empty;
    }

    // serialize_item_status_log: the entries as one compact JSON array ("[]" for none, or when one cannot be read)
    public string SerializeItemStatusLog(IReadOnlyList<string> entries)
    {
        if (entries.Count == 0)
        {
            return "[]";
        }

        string input = string.Concat(Lines(entries));

        return TickDiscord.Text(name: "item-status-log", options: [], input: input) ?? "[]";
    }

    // notify_discord_low_disk_space <owner>: the space free and the minimum in whole GB, at most one an hour per owner
    public async ValueTask LowDiskSpaceAsync(string owner, CancellationToken cancellationToken)
    {
        string webhooks = this._webhooks.For(TickWebhook.General);

        if (webhooks.Length == 0)
        {
            return;
        }

        TickToolOutput space = await this._tools.ToolAsync(
            call: new([
                "config",
                "disk-space",
                "--work",
                this._settings.Work,
                "--home",
                this._tools.Variable("HOME") ?? string.Empty,
            ]),
            cancellationToken: cancellationToken
        );

        long? availableKb = space.Trimmed.Length == 0 ? 0 : TickNumbers.Count(space.Trimmed);

        if (space.Status != 0 || availableKb is null)
        {
            await this.WarnAsync(
                message: "Could not read the available disk space: the low disk space notice is not sent",
                cancellationToken
            );

            return;
        }

        long thresholdKb = TickNumbers.Long(this._settings.MinDiskSpaceKb);
        string title = Titled("Low Disk Space", owner);

        await this.SendHourlyAsync(
            new(
                Key: "low_disk_space",
                Owner: owner,
                Kind: "low-disk-space",
                Name: "low disk space",
                Webhooks: webhooks
            ),
            [
                TickDiscord.Option("title", title),
                TickDiscord.Option("available", TickDiscord.Number(availableKb.Value / 1024 / 1024)),
                TickDiscord.Option("minimum", TickDiscord.Number(thresholdKb / 1024 / 1024)),
            ],
            cancellationToken
        );
    }

    // notify_discord_priorities_unreachable <owner>: one shared hourly key, as the feed is one endpoint for every owner
    public ValueTask PrioritiesUnreachableAsync(string owner, CancellationToken cancellationToken)
    {
        string webhooks = this._webhooks.For(TickWebhook.General);

        if (webhooks.Length == 0)
        {
            return ValueTask.CompletedTask;
        }

        return this.SendHourlyAsync(
            new(
                Key: "priorities_unreachable",
                Owner: string.Empty,
                Kind: "priorities-unreachable",
                Name: "priorities-unreachable",
                Webhooks: webhooks
            ),
            [
                TickDiscord.Option("title", Titled("Priorities API Unreachable", owner)),
                TickDiscord.Option("url", this._settings.PrioritiesEndpoint),
                TickDiscord.Option("attempts", this._settings.PrioritiesFetchRetryAttempts),
            ],
            cancellationToken
        );
    }

    // notify_discord_slow_pull <owner> <seconds> <baseline>: at most one an hour per owner
    public ValueTask SlowPullAsync(string owner, string seconds, string baseline, CancellationToken cancellationToken)
    {
        string webhooks = this._webhooks.For(TickWebhook.SlowPull);

        if (webhooks.Length == 0)
        {
            return ValueTask.CompletedTask;
        }

        return this.SendHourlyAsync(
            new(Key: "slow_pull", Owner: owner, Kind: "slow-pull", Name: "slow-pull", Webhooks: webhooks),
            [
                TickDiscord.Option("title", Titled("Slow Image Pull", owner)),
                TickDiscord.Option("duration", seconds),
                TickDiscord.Option("baseline", baseline),
            ],
            cancellationToken
        );
    }

    // notify_discord_blocked_issue_replanning <id>: no dedup of its own (the issue path's marker limits it)
    public async ValueTask BlockedIssueReplanningAsync(
        TickRepository repository,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        string webhooks = this._webhooks.For(TickWebhook.BlockedIssue);

        if (webhooks.Length == 0)
        {
            return;
        }

        string? payload = TickDiscord.Payload(
            kind: "blocked-issue-replanning",
            options:
            [
                TickDiscord.Option("title", "Re-planning Blocked Issue #" + itemId + ": " + repository.RepoFull),
                TickDiscord.Option("url", Url(repository: repository, itemType: "Issue", itemId: itemId)),
            ]
        );

        if (payload is null)
        {
            await this.WarnAsync(
                "Discord: failed to build blocked-replan payload for Issue #" + itemId,
                cancellationToken
            );

            return;
        }

        _ = await this._webhooks.PostAsync(payload: payload, urlList: webhooks, cancellationToken: cancellationToken);
    }

    // The hourly-deduped notices: nothing when a send was recorded within the hour; the payload, then the time
    // recorded once a target took it
    private async ValueTask SendHourlyAsync(
        TickHourlyNotice notice,
        IReadOnlyList<KeyValuePair<string, string>> options,
        CancellationToken cancellationToken
    )
    {
        string stateFile = this._webhooks.StateFile(key: notice.Key, owner: notice.Owner);
        long now = this._tools.Now();

        if (!this._webhooks.Allowed(stateFile: stateFile, now: now))
        {
            return;
        }

        string? payload = TickDiscord.Payload(kind: notice.Kind, options: options);

        if (payload is null)
        {
            await this.WarnAsync("Discord: failed to build " + notice.Name + " payload", cancellationToken);

            return;
        }

        await this._webhooks.SendAndRecordAsync(
            payload: payload,
            stateFile: stateFile,
            value: TickDiscord.Number(now),
            urlList: notice.Webhooks,
            cancellationToken: cancellationToken
        );
    }

    private ValueTask WarnAsync(string message, CancellationToken cancellationToken)
    {
        return this._tools.WarnAsync(message: message, cancellationToken: cancellationToken);
    }

    // "<title>", then " [<owner>]" when there is an owner
    private static string Titled(string title, string owner)
    {
        return owner.Length == 0 ? title : title + " [" + owner + "]";
    }

    private static string Url(TickRepository repository, string itemType, string itemId)
    {
        return Discord.ItemUrl.Build(
            itemType: itemType,
            itemId: itemId,
            repo: string.Empty,
            defaultRepo: repository.RepoFull
        );
    }

    private static IEnumerable<string> Lines(IReadOnlyList<string> entries)
    {
        foreach (string entry in entries)
        {
            yield return entry + "\n";
        }
    }
}
