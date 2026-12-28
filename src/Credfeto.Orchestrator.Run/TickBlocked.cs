using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// apply_blocked_label_with_reason (lib/github-status) for the tick (slice 128 of 128 of #252), as the Issue path
// (IssuePath.Blocking) and the pull request path (RestBlockingLabel) run it for their own Blocked writes:
// apply_blocked_label (gh <noun> edit --add-label Blocked, then a live read of the labels; the label created after the
// first miss; a warning after the second), then once the label is confirmed the reason as a comment and
// mark_capped_block_for_forgiveness (the runaway-blocked marker for an item at either invocation cap), and the Blocked
// notice with the same reason either way
public sealed class TickBlocked : ITickBlocked
{
    private const string LIVE_PROGRAM = "[.labels[].name] | index(\"Blocked\") != null";

    private readonly ITickNotices _notices;
    private readonly TickSettings _settings;
    private readonly ITickTools _tools;

    public TickBlocked(TickSettings settings, ITickNotices notices, ITickTools tools)
    {
        this._settings = settings;
        this._notices = notices;
        this._tools = tools;
    }

    public async ValueTask<bool> ApplyWithReasonAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string itemRepo,
        string reason,
        CancellationToken cancellationToken
    )
    {
        TickBlockedItem item = new(Repository: repository, ItemType: itemType, ItemId: itemId, ItemRepo: itemRepo);
        bool applied = await this.ApplyAsync(item: item, cancellationToken: cancellationToken);

        if (applied)
        {
            _ = await this.GitHubAsync(item: item, verb: "comment", more: ["--body", reason], cancellationToken);
            await this.MarkCappedForForgivenessAsync(item: item, cancellationToken: cancellationToken);
        }

        await this._notices.BlockedItemAsync(
            repository: repository,
            itemType: itemType,
            itemId: itemId,
            reason: reason,
            cancellationToken: cancellationToken
        );

        return applied;
    }

    // gh_noun_for_item_type: issue for an Issue, pr for anything else
    public static string Noun(string itemType)
    {
        return StringComparer.Ordinal.Equals(x: itemType, y: "Issue") ? "issue" : "pr";
    }

    // apply_blocked_label: whether the label is confirmed on the item
    private async ValueTask<bool> ApplyAsync(TickBlockedItem item, CancellationToken cancellationToken)
    {
        for (int attempt = 1; attempt <= 2; ++attempt)
        {
            _ = await this.GitHubAsync(item: item, verb: "edit", more: ["--add-label", "Blocked"], cancellationToken);

            if (await this.IsBlockedLiveAsync(item: item, cancellationToken: cancellationToken))
            {
                return true;
            }

            if (attempt == 1)
            {
                _ = await this._tools.CommandAsync(
                    program: "gh",
                    arguments:
                    [
                        "label",
                        "create",
                        "Blocked",
                        "--repo",
                        item.ItemRepo,
                        "--color",
                        "d73a4a",
                        "--description",
                        "Needs human attention",
                    ],
                    cancellationToken: cancellationToken
                );
            }
        }

        await this._tools.WarnAsync(
            message: "Failed to verify Blocked label on "
                + item.ItemType
                + " #"
                + item.ItemId
                + " in "
                + item.ItemRepo
                + " after retry",
            cancellationToken: cancellationToken
        );

        return false;
    }

    // _live_item_blocked_label_status: a live read of the labels, never the tick's own JSON; only a "true" line counts
    private async ValueTask<bool> IsBlockedLiveAsync(TickBlockedItem item, CancellationToken cancellationToken)
    {
        TickToolOutput live = await this.GitHubAsync(
            item: item,
            verb: "view",
            more: ["--json", "labels", "--jq", LIVE_PROGRAM],
            cancellationToken
        );

        return live.Output.Split('\n').Any(static line => StringComparer.Ordinal.Equals(x: line, y: "true"));
    }

    // mark_capped_block_for_forgiveness (lib/state): the runaway-blocked marker for an item whose invocation total or
    // idle count is at its cap, so a human clearing Blocked hands it a fresh budget; counters that cannot be read leave
    // it unwritten
    private async ValueTask MarkCappedForForgivenessAsync(TickBlockedItem item, CancellationToken cancellationToken)
    {
        (string TotalCap, string IdleCap)? caps = item.ItemType switch
        {
            "PullRequest" => (this._settings.MaxPrTotalInvocations, this._settings.MaxPrIdleInvocations),
            "Issue" => (this._settings.MaxIssueTotalInvocations, this._settings.MaxIssueIdleInvocations),
            _ => null,
        };

        if (caps is not { } known)
        {
            return;
        }

        string where = item.ItemType + " #" + item.ItemId + " in " + item.ItemRepo;
        (long Total, long Idle)? counts = await TickState.InvocationCountsAsync(
            tools: this._tools,
            sessionDirectory: item.Repository.SessionBaseDir,
            itemType: item.ItemType,
            itemId: item.ItemId,
            cancellationToken: cancellationToken
        );

        if (counts is not { } read)
        {
            await this._tools.WarnAsync(
                message: "Could not read the invocation counters of "
                    + where
                    + ": the runaway-blocked marker is not written this time",
                cancellationToken: cancellationToken
            );

            return;
        }

        if (!AtCap(count: read.Total, cap: known.TotalCap) && !AtCap(count: read.Idle, cap: known.IdleCap))
        {
            return;
        }

        bool marked = await TickState.WriteAsync(
            tools: this._tools,
            command: "mark",
            sessionDirectory: item.Repository.SessionBaseDir,
            itemType: item.ItemType,
            itemId: item.ItemId,
            kind: "runaway-blocked",
            cancellationToken: cancellationToken
        );

        if (!marked)
        {
            await this._tools.WarnAsync(
                message: "Failed to write runaway-blocked marker for "
                    + where
                    + ": invocation budget will not auto-reset once a human clears the Blocked label",
                cancellationToken: cancellationToken
            );
        }
    }

    private static bool AtCap(long count, string cap)
    {
        return TickNumbers.Parse(cap) is { } limit && count >= limit;
    }

    // gh <noun> <verb> <id> --repo <item repo> <more>...
    private ValueTask<TickToolOutput> GitHubAsync(
        TickBlockedItem item,
        string verb,
        IReadOnlyList<string> more,
        CancellationToken cancellationToken
    )
    {
        return this._tools.CommandAsync(
            program: "gh",
            arguments: [Noun(item.ItemType), verb, item.ItemId, "--repo", item.ItemRepo, .. more],
            cancellationToken: cancellationToken
        );
    }
}
