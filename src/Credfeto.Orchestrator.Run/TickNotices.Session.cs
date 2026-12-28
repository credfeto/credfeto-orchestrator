using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The notices after run session: notify_discord_permission_denials (hourly per repository),
// notify_discord_session_stalled (hourly per item, the final message redacted then masked) and session_died_notice's
// claude-error, rate-limited and pull-failed notices (lib/discord's _discord_send_item_error and
// notify_discord_rate_limited, never deduped) and host-health (hourly per failure key). The die itself is the caller's
public sealed partial class TickNotices
{
    // The answer's fields session_died_notice reads: the death's notice kind, its text, its extra value (the rate
    // limit's reset time or the host-health key) and the unparseable rate limit flag
    private const int NOTICE_KIND = 9;

    private const int NOTICE_TEXT = 10;

    private const int NOTICE_EXTRA = 11;

    private const int ERROR_LENGTH = 900;

    public async ValueTask PermissionDenialsAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string first,
        string second,
        CancellationToken cancellationToken
    )
    {
        string webhooks = this._webhooks.For(TickWebhook.Permissions);

        if (webhooks.Length == 0)
        {
            return;
        }

        string count = second.Length == 0 ? "?" : second;
        string? summary = TickDiscord.Text(
            name: "truncate",
            options: [TickDiscord.Option("max-length", TickDiscord.Number(ERROR_LENGTH))],
            input: first
        );

        if (summary is null)
        {
            await this.WarnAsync("Discord: failed to build permission-denials payload", cancellationToken);

            return;
        }

        string title = TickDiscord.Slice(
            text: "Permission Denials (" + count + "): " + repository.RepoFull,
            length: TITLE_LENGTH
        );

        await this.SendHourlyAsync(
            new(
                Key: "permission_denials",
                Owner: repository.RepoFull,
                Kind: "permission-denials",
                Name: "permission-denials",
                Webhooks: webhooks
            ),
            [
                TickDiscord.Option("title", title),
                TickDiscord.Option("url", Url(repository: repository, itemType: itemType, itemId: itemId)),
                TickDiscord.Option("summary", summary),
            ],
            cancellationToken
        );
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
        string webhooks = this._webhooks.For(TickWebhook.Permissions);

        if (webhooks.Length == 0)
        {
            return ValueTask.CompletedTask;
        }

        return this.SendHourlyAsync(
            new(
                Key: "session_stalled",
                Owner: repository.RepoFull + "_" + itemType + "_" + itemId,
                Kind: "session-stalled",
                Name: "session-stalled",
                Webhooks: webhooks
            ),
            [
                TickDiscord.Option("repository", repository.RepoFull),
                TickDiscord.Option("item", itemType + " #" + itemId),
                TickDiscord.Option("url", Url(repository: repository, itemType: itemType, itemId: itemId)),
                TickDiscord.Option("count", first.Length == 0 ? "0" : first),
                TickDiscord.Option("commands", second),
                TickDiscord.Option("message", SecretRedaction.Redact(third)),
            ],
            cancellationToken
        );
    }

    public async ValueTask SessionDiedAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        if (StringComparer.Ordinal.Equals(x: Field(fields: fields, index: UNPARSEABLE_RATE_LIMIT), y: "1"))
        {
            await this.ReportUnparseableRateLimitAsync(
                repository: repository,
                itemType: itemType,
                itemId: itemId,
                message: Field(fields: fields, index: NOTICE_TEXT),
                cancellationToken: cancellationToken
            );
        }

        await this.SessionDiedNoticeAsync(
            repository: repository,
            itemType: itemType,
            itemId: itemId,
            fields: fields,
            cancellationToken: cancellationToken
        );
    }

    // session_died_notice's notice for the kind of death the session met
    private ValueTask SessionDiedNoticeAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        string kind = Field(fields: fields, index: NOTICE_KIND);
        string text = Field(fields: fields, index: NOTICE_TEXT);
        string extra = Field(fields: fields, index: NOTICE_EXTRA);

        return kind switch
        {
            "claude-error" => this.ItemErrorAsync(
                new(
                    Title: "Claude Error: " + repository.RepoFull,
                    Repository: repository,
                    ItemType: itemType,
                    ItemId: itemId
                ),
                text,
                cancellationToken
            ),
            "pull-failed" => this.ItemErrorAsync(
                new(
                    Title: "Image Pull Failed: " + repository.RepoFull,
                    Repository: repository,
                    ItemType: itemType,
                    ItemId: itemId
                ),
                text,
                cancellationToken
            ),
            "rate-limited" => this.RateLimitedAsync(
                new(
                    Title: "Rate Limited: " + repository.RepoFull,
                    Repository: repository,
                    ItemType: itemType,
                    ItemId: itemId
                ),
                text,
                extra,
                cancellationToken
            ),
            "host-health" => this.HostHealthAsync(failureKey: extra, message: text, cancellationToken),
            _ => ValueTask.CompletedTask,
        };
    }

    // notify_discord_claude_error and notify_discord_pull_failed: the error cut to 900 characters
    internal async ValueTask ItemErrorAsync(TickItemNotice notice, string error, CancellationToken cancellationToken)
    {
        string webhooks = this._webhooks.For(TickWebhook.General);

        if (webhooks.Length == 0)
        {
            return;
        }

        string? payload = TickDiscord.Payload(
            kind: "item-error",
            options:
            [
                TickDiscord.Option("title", notice.Title),
                TickDiscord.Option(
                    "url",
                    Url(repository: notice.Repository, itemType: notice.ItemType, itemId: notice.ItemId)
                ),
                TickDiscord.Option("error", Cut(error)),
            ]
        );

        await this.PostOrWarnAsync(
            payload: payload,
            webhooks: webhooks,
            failure: "Discord: failed to build error payload",
            cancellationToken
        );
    }

    // notify_discord_rate_limited: the reset time as Discord's local and relative timestamps, when there is one
    private async ValueTask RateLimitedAsync(
        TickItemNotice notice,
        string error,
        string reset,
        CancellationToken cancellationToken
    )
    {
        string webhooks = this._webhooks.For(TickWebhook.General);

        if (webhooks.Length == 0)
        {
            return;
        }

        string display = reset.Length == 0 ? string.Empty : "<t:" + reset + ":t> (<t:" + reset + ":R>)";
        string? payload = TickDiscord.Payload(
            kind: "rate-limited",
            options:
            [
                TickDiscord.Option("title", notice.Title),
                TickDiscord.Option(
                    "url",
                    Url(repository: notice.Repository, itemType: notice.ItemType, itemId: notice.ItemId)
                ),
                TickDiscord.Option("error", Cut(error)),
                TickDiscord.Option("reset", display),
            ]
        );

        await this.PostOrWarnAsync(
            payload: payload,
            webhooks: webhooks,
            failure: "Discord: failed to build rate-limit payload",
            cancellationToken
        );
    }

    // notify_discord_host_health <key> <message>: at most one an hour per failure key
    private ValueTask HostHealthAsync(string failureKey, string message, CancellationToken cancellationToken)
    {
        string webhooks = this._webhooks.For(TickWebhook.General);

        if (webhooks.Length == 0)
        {
            return ValueTask.CompletedTask;
        }

        return this.SendHourlyAsync(
            new(
                Key: "host_health_" + failureKey,
                Owner: string.Empty,
                Kind: "host-health",
                Name: "host health",
                Webhooks: webhooks
            ),
            [TickDiscord.Option("title", "Host Health: " + failureKey), TickDiscord.Option("message", message)],
            cancellationToken
        );
    }

    private async ValueTask PostOrWarnAsync(
        string? payload,
        string webhooks,
        string failure,
        CancellationToken cancellationToken
    )
    {
        if (payload is null)
        {
            await this.WarnAsync(failure, cancellationToken);

            return;
        }

        _ = await this._webhooks.PostAsync(payload: payload, urlList: webhooks, cancellationToken: cancellationToken);
    }

    private static string Cut(string text)
    {
        return text.Length > ERROR_LENGTH ? text[..ERROR_LENGTH] : text;
    }

    private static string Field(IReadOnlyList<string> fields, int index)
    {
        return index < fields.Count ? fields[index] : string.Empty;
    }
}
