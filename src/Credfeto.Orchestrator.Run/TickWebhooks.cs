using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/discord's webhook choice, post and dedup files for the tick's notices (slice 128 of 128 of #252):
// _discord_webhook_for (each category's DISCORD_WEBHOOK_URL_* when set and not empty, else the next one along, ending
// at DISCORD_WEBHOOK_URL), _discord_post (every URL of the white-space separated list, split as WebhookPoster splits
// it, a failure warned about by position, never by URL), _discord_dedup_state_file (as DedupNotice.StateFile names it),
// _discord_dedup_allowed (NoticeDedup) and _discord_send_and_record
internal sealed class TickWebhooks
{
    private readonly TickSettings _settings;
    private readonly ITickTools _tools;

    public TickWebhooks(TickSettings settings, ITickTools tools)
    {
        this._settings = settings;
        this._tools = tools;
    }

    public string For(TickWebhook category)
    {
        TickSettings s = this._settings;

        return category switch
        {
            TickWebhook.BlockedIssue => First(s.DiscordWebhookBlockedIssue, s.DiscordWebhookBlocked, s.DiscordWebhook),
            TickWebhook.BlockedPullRequest => First(
                s.DiscordWebhookBlockedPr,
                s.DiscordWebhookBlocked,
                s.DiscordWebhook
            ),
            TickWebhook.AwaitingApproval => First(s.DiscordWebhookAwaitingApproval, s.DiscordWebhook),
            TickWebhook.Permissions => First(s.DiscordWebhookPermissions, s.DiscordWebhook),
            TickWebhook.SlowPull => First(s.DiscordWebhookSlowPull, s.DiscordWebhook),
            _ => s.DiscordWebhook,
        };
    }

    // <state dir>/.<key>_<owner, or _global>.state, every slash in the owner made an underscore
    public string StateFile(string key, string owner)
    {
        string slug = owner.Length == 0 ? "_global" : owner.Replace(oldChar: '/', newChar: '_');

        return this._settings.OrchestratorStateDir + "/." + key + "_" + slug + ".state";
    }

    // Whether no send was recorded in the state file within the hour
    public bool Allowed(string stateFile, long now)
    {
        bool isFile = this._tools.IsFile(stateFile);
        string firstLine = isFile ? FirstLine(this._tools.ReadText(stateFile)) : string.Empty;

        return NoticeDedup.Decide(isRegularFile: isFile, firstLine: Encoding.UTF8.GetBytes(firstLine), now: now)
            != NoticeDecision.Suppressed;
    }

    // Whether at least one target of the list accepted the payload
    public async ValueTask<bool> PostAsync(string payload, string urlList, CancellationToken cancellationToken)
    {
        List<string> urls =
        [
            .. WebhookPoster
                .Split(Encoding.UTF8.GetBytes(urlList))
                .Select(static url => Encoding.UTF8.GetString(url.Span)),
        ];
        int delivered = 0;

        for (int position = 1; position <= urls.Count; ++position)
        {
            if (
                await this._tools.PostAsync(
                    payload: payload,
                    url: urls[position - 1],
                    cancellationToken: cancellationToken
                )
            )
            {
                ++delivered;
            }
            else
            {
                string failed =
                    urls.Count > 1
                        ? "Discord webhook notification failed (target "
                            + TickDiscord.Number(position)
                            + " of "
                            + TickDiscord.Number(urls.Count)
                            + ")"
                        : "Discord webhook notification failed";
                await this._tools.WarnAsync(message: failed, cancellationToken: cancellationToken);
            }
        }

        return delivered > 0;
    }

    // The payload posted and, only when a target accepted it, the value recorded in the state file
    public async ValueTask SendAndRecordAsync(
        string payload,
        string stateFile,
        string value,
        string urlList,
        CancellationToken cancellationToken
    )
    {
        if (await this.PostAsync(payload: payload, urlList: urlList, cancellationToken: cancellationToken))
        {
            _ = this._tools.WriteText(path: stateFile, content: value + "\n");
        }
    }

    public static string FirstLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        int end = text.IndexOf('\n', System.StringComparison.Ordinal);

        return end < 0 ? text : text[..end];
    }

    private static string First(params string[] values)
    {
        return values.FirstOrDefault(static value => value.Length > 0) ?? string.Empty;
    }
}
