using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// notify_discord_work_item (lib/discord) with lib/workflow-board's Discord-only helpers: coarse_status_for_substatus
// and priority_name_for_rank (RestBoard's), _round_marker_and_cap_for_substatus, count_pr_comments_matching,
// coverage_summary_for_branch and enrich_substatus_with_round_progress. start and resume are sent every time and clear
// the waiting latch; waiting is latched on the hash of what it shows until that changes
public sealed partial class TickNotices
{
    private const string WAITING = "waiting";

    public async ValueTask WorkItemAsync(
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
        if (this._webhooks.For(TickWebhook.General) is not { Length: > 0 } webhooks)
        {
            return;
        }

        if (Color(kind) is not { } color)
        {
            await this.WarnAsync("Discord: unknown notification type '" + kind + "'", cancellationToken);

            return;
        }

        (string status, string substatus) = await this.StatusesAsync(
            new(
                Repository: repository,
                ItemId: itemId,
                Substatus: string.Empty,
                Branch: branch,
                CommentsJson: commentsJson
            ),
            itemType,
            cancellationToken
        );
        string priorityName = RestBoard.PriorityName(Encoding.UTF8.GetBytes(priority));
        string shownProgress = progress.Length == 0 ? "Running" : progress;
        string? payload = TickDiscord.Payload(
            kind: "work-item",
            options:
            [
                TickDiscord.Option("color", color),
                TickDiscord.Option("title", title),
                TickDiscord.Option("url", Url(repository: repository, itemType: itemType, itemId: itemId)),
                TickDiscord.Option("repository", repository.RepoFull),
                TickDiscord.Option("type", itemType),
                TickDiscord.Option("status", status),
                TickDiscord.Option("substatus", substatus),
                TickDiscord.Option("priority", priorityName),
                TickDiscord.Option("progress", shownProgress),
                TickDiscord.Option("overall", overall),
            ]
        );

        if (payload is null)
        {
            await this.WarnAsync("Discord: failed to build payload for " + itemType + " #" + itemId, cancellationToken);

            return;
        }

        await this.SendWorkItemAsync(
            waiting: StringComparer.Ordinal.Equals(x: kind, y: WAITING),
            payload: payload,
            latch: this._webhooks.StateFile(key: "work_item_waiting", owner: repository.RepoFull + "/" + itemId),
            shown: substatus + "\n" + shownProgress + "\n" + priorityName,
            webhooks: webhooks,
            cancellationToken: cancellationToken
        );
    }

    // The card's coarse status and its sub-status with the round progress, from the sub-status the board holds
    private async ValueTask<(string Status, string Substatus)> StatusesAsync(
        TickRoundRequest request,
        string itemType,
        CancellationToken cancellationToken
    )
    {
        string raw = await this._board.SubstatusAsync(
            repository: request.Repository,
            itemType: itemType,
            itemId: request.ItemId,
            cancellationToken
        );
        string substatus = await this.EnrichAsync(request with { Substatus = raw }, cancellationToken);

        return (RestBoard.CoarseStatus(Encoding.UTF8.GetBytes(raw)), substatus);
    }

    // start and resume: the latch cleared and the notice sent; waiting: sent and latched unless the latch holds the
    // hash of what it shows
    private async ValueTask SendWorkItemAsync(
        bool waiting,
        string payload,
        string latch,
        string shown,
        string webhooks,
        CancellationToken cancellationToken
    )
    {
        if (!waiting)
        {
            _ = this._tools.Delete(latch);
            _ = await this._webhooks.PostAsync(
                payload: payload,
                urlList: webhooks,
                cancellationToken: cancellationToken
            );

            return;
        }

        string hash = Sha256(shown);
        string recorded = TickWebhooks.FirstLine(this._tools.IsFile(latch) ? this._tools.ReadText(latch) : null);

        if (StringComparer.Ordinal.Equals(x: recorded.Trim(), y: hash))
        {
            return;
        }

        await this._webhooks.SendAndRecordAsync(
            payload: payload,
            stateFile: latch,
            value: hash,
            urlList: webhooks,
            cancellationToken: cancellationToken
        );
    }

    // green for start, gold for resume, grey for an item parked waiting
    private static string? Color(string kind)
    {
        return kind switch
        {
            "start" => "3066993",
            "resume" => "15844367",
            WAITING => "9807270",
            _ => null,
        };
    }

    // enrich_substatus_with_round_progress: "<substatus> (round <count> of <cap>)" for the four round-tracked phases,
    // AI Coverage with its coverage summary after the cap; any other status as it is
    private async ValueTask<string> EnrichAsync(TickRoundRequest request, CancellationToken cancellationToken)
    {
        (string Marker, string Cap)? round = this.Round(request.Substatus);

        if (round is not { } tracked)
        {
            return request.Substatus;
        }

        long count = await this.CountCommentsAsync(request: request, marker: tracked.Marker, cancellationToken);
        string summary = StringComparer.Ordinal.Equals(x: request.Substatus, y: "AI Coverage")
            ? await this.CoverageAsync(repository: request.Repository, branch: request.Branch, cancellationToken)
            : string.Empty;
        string suffix = summary.Length > 0 ? ", " + summary : string.Empty;

        return request.Substatus + " (round " + TickDiscord.Number(count) + " of " + tracked.Cap + suffix + ")";
    }

    // _round_marker_and_cap_for_substatus
    private (string Marker, string Cap)? Round(string substatus)
    {
        TickSettings s = this._settings;

        return substatus switch
        {
            "AI Simplify" => (s.RoundMarkerSimplify, s.MaxSimplifyIterations),
            "AI Review" => (s.RoundMarkerCodeReview, s.MaxCodeReviewIterations),
            "AI Security Review" => (s.RoundMarkerSecurityReview, s.MaxSecurityReviewIterations),
            "AI Coverage" => (s.RoundMarkerCoverage, s.MaxCoverageIterations),
            _ => null,
        };
    }

    // count_pr_comments_matching: the comments whose body holds the marker, from the comments the caller had or,
    // without them, fetch_pr_fields_json's read of the pull request's; 0 when they cannot be read
    private async ValueTask<long> CountCommentsAsync(
        TickRoundRequest request,
        string marker,
        CancellationToken cancellationToken
    )
    {
        string source =
            request.CommentsJson.Length > 0
                ? "{\"comments\":" + request.CommentsJson + "}"
                : await this.FetchCommentsAsync(request: request, cancellationToken: cancellationToken);

        return CountMatching(json: source, marker: marker);
    }

    // fetch_pr_fields_json <number> comments: gh pr view tried GH_ITEM_FETCH_RETRY_ATTEMPTS times, the delay slept
    // between tries (none when it is not above 0): the first read that succeeded, empty when none did
    private async ValueTask<string> FetchCommentsAsync(TickRoundRequest request, CancellationToken cancellationToken)
    {
        long attempts = TickNumbers.Parse(this._settings.GhItemFetchRetryAttempts) ?? 0;
        long delay = TickNumbers.Parse(this._settings.GhItemFetchRetryDelaySecs) ?? 0;

        for (long attempt = 1; attempt <= attempts; ++attempt)
        {
            TickToolOutput read = await this._tools.ToolAsync(
                call: TickGitHub.Call([
                    "pr",
                    "view",
                    request.ItemId,
                    "--repo",
                    request.Repository.RepoFull,
                    "--json",
                    "comments",
                ]),
                cancellationToken: cancellationToken
            );

            if (read.Status == 0)
            {
                return read.Output;
            }

            if (attempt < attempts && delay > 0)
            {
                await this._tools.PauseAsync(
                    seconds: (int)Math.Min(val1: delay, val2: int.MaxValue),
                    cancellationToken: cancellationToken
                );
            }
        }

        return string.Empty;
    }

    internal static long CountMatching(string json, string marker)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);

            if (
                document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(propertyName: "comments", value: out JsonElement comments)
                || comments.ValueKind != JsonValueKind.Array
            )
            {
                return 0;
            }

            long count = 0;

            foreach (JsonElement comment in comments.EnumerateArray())
            {
                if (
                    comment.ValueKind == JsonValueKind.Object
                    && comment.TryGetProperty(propertyName: "body", value: out JsonElement body)
                    && body.ValueKind == JsonValueKind.String
                    && body.GetString()!.Contains(value: marker, comparisonType: StringComparison.Ordinal)
                )
                {
                    ++count;
                }
            }

            return count;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    // coverage_summary_for_branch: each language's Overall percentage from the branch's COVERAGE.md on origin, read
    // with git show (the checkout may be on another branch), joined by ", "; empty when it cannot be read
    private async ValueTask<string> CoverageAsync(
        TickRepository repository,
        string branch,
        CancellationToken cancellationToken
    )
    {
        if (branch.Length == 0 || !this._tools.IsDirectory(repository.RepoWorkDir + "/.git"))
        {
            return string.Empty;
        }

        TickToolOutput shown = await this._tools.CommandAsync(
            program: "git",
            arguments: ["-C", repository.RepoWorkDir, "show", "origin/" + branch + ":COVERAGE.md"],
            cancellationToken: cancellationToken
        );

        return shown.Status == 0 ? CoverageSummary(shown.Output) : string.Empty;
    }

    internal static string CoverageSummary(string coverage)
    {
        return string.Join(
            separator: ", ",
            values: CoverageRow()
                .Matches(coverage)
                .Select(static match => match.Groups["language"].Value + " " + match.Groups["percent"].Value)
        );
    }

    internal static string Sha256(string content)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }

    [GeneratedRegex(
        pattern: @"\*\*Overall \((?<language>[^)\n]+)\)\*\* \| \*\*(?<percent>[0-9]+(\.[0-9]+)?%)\*\*",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CoverageRow();
}
