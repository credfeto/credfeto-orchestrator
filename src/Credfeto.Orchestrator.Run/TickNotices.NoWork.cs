using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// notify_discord_no_work (lib/discord) with _no_work_title and _build_no_work_item_breakdown (the Discord library's
// no-work-title and no-work-breakdown): the same title and breakdown are sent at most once an hour per owner, a changed
// one at once. The state file holds the hash of both and the time it was sent, written whether or not a target took it
public sealed partial class TickNotices
{
    private const long HOUR_SECONDS = 3600;

    public async ValueTask NoWorkAsync(
        string owner,
        TickCounters? counters,
        string itemsJson,
        CancellationToken cancellationToken
    )
    {
        string webhooks = this._webhooks.For(TickWebhook.General);

        if (webhooks.Length == 0)
        {
            return;
        }

        string? title = Title(owner: owner, counters: counters);

        if (title is null)
        {
            await this.WarnAsync("Discord: failed to build the no-work title", cancellationToken);

            return;
        }

        string description = TickDiscord.Text(
            name: "no-work-breakdown",
            options:
            [
                TickDiscord.Option("default-repo", string.Empty),
                TickDiscord.Option("length-unit", "characters"),
            ],
            input: itemsJson.Length == 0 ? "[]" : itemsJson
        ) ?? string.Empty;
        string hash = Sha256(title + "\n" + description);
        string stateFile = this._webhooks.StateFile(key: "no_work", owner: owner);
        long now = this._tools.Now();

        if (this.SentWithinTheHour(stateFile: stateFile, hash: hash, now: now))
        {
            return;
        }

        string? payload = TickDiscord.Payload(
            kind: "no-work",
            options: [TickDiscord.Option("title", title), TickDiscord.Option("description", description)]
        );

        if (payload is null)
        {
            await this.WarnAsync("Discord: failed to build no-work payload", cancellationToken);

            return;
        }

        _ = await this._webhooks.PostAsync(payload: payload, urlList: webhooks, cancellationToken: cancellationToken);
        _ = this._tools.WriteText(path: stateFile, content: hash + "\n" + TickDiscord.Number(now) + "\n");
    }

    // Whether the state file records this hash sent less than an hour ago
    private bool SentWithinTheHour(string stateFile, string hash, long now)
    {
        if (!this._tools.IsFile(stateFile))
        {
            return false;
        }

        string[] lines = (this._tools.ReadText(stateFile) ?? string.Empty).Split('\n');
        long? sent = lines.Length > 1 ? TickNumbers.Count(lines[1]) : null;

        return StringComparer.Ordinal.Equals(x: lines[0], y: hash) && sent is { } time && now - time < HOUR_SECONDS;
    }

    // The empty-queue call (no counters) counts nothing
    private static string? Title(string owner, TickCounters? counters)
    {
        return TickDiscord.Text(
            name: "no-work-title",
            options:
            [
                TickDiscord.Option("owner", owner),
                TickDiscord.Option("blocked", TickDiscord.Number(counters?.Blocked ?? 0)),
                TickDiscord.Option("unchanged", TickDiscord.Number(counters?.Unchanged ?? 0)),
                TickDiscord.Option("active-repo", TickDiscord.Number(counters?.ActiveRepo ?? 0)),
                TickDiscord.Option("not-open", TickDiscord.Number(counters?.NotOpen ?? 0)),
                TickDiscord.Option("errors", TickDiscord.Number(counters?.Error ?? 0)),
                TickDiscord.Option("human-driven", TickDiscord.Number(counters?.HumanDriven ?? 0)),
            ],
            input: null
        );
    }
}
