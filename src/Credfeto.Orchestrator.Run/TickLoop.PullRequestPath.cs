using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/github's pr_path_for_item and its _pr_path_* helpers (slice 128 of 128 of #252): run pr-path's request built as
// bash built it, its answer taken as bash took it
public sealed partial class TickLoop
{
    private const int PR_HEAD_FIELDS = 15;

    private const int PR_RECORD_FIELDS = 19;

    private static readonly string[] DieReasons =
    [
        "pr-counters",
        "env-unblocks",
        "issue-counters",
        "fingerprint",
        "issue-fingerprint",
        "session-dir",
        "merge-state-file",
        "ci-state-file",
    ];

    private static readonly string[] SkipCounters = ["error", "unchanged", "blocked", "not-open", "human-driven", ""];

    // true to go on to the Work block (OpenPr the pivot's pull request, empty when there is none); false when the item
    // is skipped this tick, counted and recorded
    private async ValueTask<bool> PullRequestPathAsync(
        TickItem item,
        TickRepository repository,
        string mode,
        string plan,
        CancellationToken cancellationToken
    )
    {
        item.OpenPr = "";
        IReadOnlyList<string>? request = this.PullRequestPathRequest(
            item: item,
            repository: repository,
            mode: mode,
            plan: plan
        );
        IReadOnlyList<string> fields = (
            request is null
                ? null
                : await this._parts.Steps.PullRequestPathAnswerAsync(
                    request: request,
                    cancellationToken: cancellationToken
                )
        ) ?? [];

        if (!this.TakePullRequestPath(item: item, fields: fields))
        {
            await this.PullRequestPathUnusableAsync(item: item, mode: mode, cancellationToken: cancellationToken);

            return false;
        }

        if (
            item.OpenPr.Length != 0
            && !StringComparer.Ordinal.Equals(x: fields[14], y: "0")
            && StringComparer.Ordinal.Equals(x: fields[15], y: "OPEN")
        )
        {
            await this.LinkPivotAsync(
                pullRequest: item.OpenPr,
                repository: repository,
                pullRequestJson: item.PrJson,
                cancellationToken: cancellationToken
            );
        }

        if (StringComparer.Ordinal.Equals(x: fields[6], y: "1"))
        {
            this._skipRepos.Add(item.Repo);
        }

        return fields[1] switch
        {
            "work" or "no-pr" => true,
            "died" => throw new TickDiedException(
                PullRequestPathDeath(item: item, repository: repository, reason: fields[7])
            ),
            _ => await this.PullRequestPathSkipAsync(
                item: item,
                repository: repository,
                fields: fields,
                cancellationToken: cancellationToken
            ),
        };
    }

    private async ValueTask<bool> PullRequestPathSkipAsync(
        TickItem item,
        TickRepository repository,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        this.Count(fields[2]);

        if (fields[8].Length != 0)
        {
            await this._parts.Notices.BlockedItemAsync(
                repository: repository,
                itemType: fields[8],
                itemId: item.Id,
                reason: "",
                cancellationToken: cancellationToken
            );
        }

        if (fields[5].Length != 0)
        {
            this.RecordAs(type: fields[3], id: fields[4], repo: item.Repo, reason: fields[5]);
        }

        return false;
    }

    // A skip's counter, as main's case counted it
    private void Count(string counter)
    {
        switch (counter)
        {
            case "error":
                ++this.Counters.Error;

                break;
            case "unchanged":
                ++this.Counters.Unchanged;

                break;
            case "blocked":
                ++this.Counters.Blocked;

                break;
            case "not-open":
                ++this.Counters.NotOpen;

                break;
            case "human-driven":
                ++this.Counters.HumanDriven;

                break;
        }
    }

    // The answer's nine verdict fields, the login, trusted logins, pivot pull request, Issue and pull request JSON, the
    // count of the read's fields and those fields, then the records of the rest of the path; false when it is not that
    private bool TakePullRequestPath(TickItem item, IReadOnlyList<string> fields)
    {
        if (fields.Count < PR_HEAD_FIELDS || fields[14] is not ("0" or "20" or "21"))
        {
            return false;
        }

        int count = int.Parse(s: fields[14], provider: CultureInfo.InvariantCulture);
        int records = fields.Count - PR_HEAD_FIELDS - count;

        bool workWithoutRecords = StringComparer.Ordinal.Equals(x: fields[1], y: "work") && records == 0;

        if (records < 0 || !IsPullRequestPathVerdict(fields) || workWithoutRecords)
        {
            return false;
        }

        if (
            !this.TakeRead(
                item: item,
                head: [.. fields.Skip(9).Take(6)],
                read: [.. fields.Skip(PR_HEAD_FIELDS).Take(count)]
            )
        )
        {
            return false;
        }

        return records == 0 || this.TakeRecords(item: item, values: [.. fields.Skip(PR_HEAD_FIELDS + count)]);
    }

    // _pr_path_verdict
    private static bool IsPullRequestPathVerdict(IReadOnlyList<string> fields)
    {
        if (
            !StringComparer.Ordinal.Equals(x: fields[0], y: "pr-path")
            || fields[3] is not (PULL_REQUEST or ISSUE)
            || !IsItemNumber(fields[4])
            || fields[6] is not ("0" or "1")
            || fields[8] is not ("" or ISSUE)
        )
        {
            return false;
        }

        return fields[1] switch
        {
            "work" or "no-pr" => fields[2].Length == 0 && fields[7].Length == 0,
            "died" => fields[2].Length == 0 && DieReasons.Contains(value: fields[7], comparer: StringComparer.Ordinal),
            "skip" => fields[7].Length == 0
                && SkipCounters.Contains(value: fields[2], comparer: StringComparer.Ordinal),
            _ => false,
        };
    }

    // One to nine digits without a leading zero
    private static bool IsItemNumber(string text)
    {
        return text.Length is > 0 and < 10
            && text[0] is >= '1' and <= '9'
            && text.All(static c => c is >= '0' and <= '9');
    }

    // _pr_path_take: the login, the trusted logins, the pivot's pull request, the pull request JSON and the read's
    // fields; false, after the login and logins only, when the fields are not that read's answer
    private bool TakeRead(TickItem item, IReadOnlyList<string> head, IReadOnlyList<string> read)
    {
        if (head[0].Length != 0)
        {
            this.Run.GhMe = head[0];
        }

        if (head[1].Length != 0)
        {
            item.TrustedLogins = head[1];
            this.Run.TrustedLoginsJson = head[1];
        }

        if (head[2].Length != 0 && !IsItemNumber(head[2]))
        {
            return false;
        }

        item.OpenPr = head[2];

        if (head[4].Length != 0)
        {
            item.PrJson = head[4];
        }

        if (read.Count == 0)
        {
            return true;
        }

        if (read.Count != 20 && this.Run.GhMe.Length == 0 || read[10] is not ("true" or "false"))
        {
            return false;
        }

        item.PrRouting = [.. read.Skip(14).Take(4)];
        item.PrLabels = [.. read.Skip(18).Take(2)];
        item.PrFields = [.. read.Take(10), .. read.Skip(20)];

        return true;
    }

    // _pr_path_take_records: the item's pull request values, the invocation counters, the repository's auto-merge
    // setting and the board listing; false, setting nothing, when the records are not that
    private bool TakeRecords(TickItem item, IReadOnlyList<string> values)
    {
        if (
            values.Count < PR_RECORD_FIELDS
            || (values.Count - PR_RECORD_FIELDS) % 2 != 0
            || values[14] is not ("set" or "")
            || values[18] is not ("1" or "")
            || values[12] is not ("0" or "1")
        )
        {
            return false;
        }

        item.PrJson = values[0];
        item.PrReviewComments = values[1];
        item.PrIssueComments = values[2];
        item.PrRequiredChecks = values[3];
        item.PrBaseRequiresChecks = values[4];
        item.PrMergeState = values[9];
        item.PrHasUnaddressedComment = values[10];
        item.PrIdleAdvance = values[12];
        item.PrNextPhase = values[13];
        this.TakeCaches(item: item, values: values);

        return true;
    }

    private void TakeCaches(TickItem item, IReadOnlyList<string> values)
    {
        if (StringComparer.Ordinal.Equals(x: values[14], y: "set"))
        {
            this.Run.PrInvocationTotal = values[15];
            this.Run.PrInvocationIdle = values[16];
        }

        TickBoardState board = this._parts.Board.State;

        if (values[17].Length != 0)
        {
            board.RepoAutoMergeAllowed[item.Repo] = values[17];
        }

        if (values[18].Length != 0 && item.Repository is { } repository)
        {
            board.ItemStatusFetched[repository.RepoFull] = "1";
        }

        for (int at = PR_RECORD_FIELDS; at + 1 < values.Count; at += 2)
        {
            board.ItemStatusOptionId[values[at]] = values[at + 1];
        }
    }

    // _pr_path_unusable
    private async ValueTask PullRequestPathUnusableAsync(
        TickItem item,
        string mode,
        CancellationToken cancellationToken
    )
    {
        bool direct = StringComparer.Ordinal.Equals(x: mode, y: "direct");
        await this.Log.WarnAsync(
            message: this.Settings.OrchestratorCmd
                + " run pr-path gave no usable answer for "
                + (direct ? "PR" : ISSUE)
                + " #"
                + item.Id
                + " in "
                + item.Repo
                + " - skipping this item for now",
            cancellationToken: cancellationToken
        );
        ++this.Counters.Error;
        this._skipRepos.Add(item.Repo);
        this.RecordAs(
            type: direct ? PULL_REQUEST : ISSUE,
            id: item.Id,
            repo: item.Repo,
            reason: "the tool gave no usable answer - skipping this item for now"
        );
    }

    // _pr_path_die's messages, for the item (the Issue on the pivot) and its pull request
    private static string PullRequestPathDeath(TickItem item, TickRepository repository, string reason)
    {
        string number = item.Id;
        string pullRequest = item.OpenPr.Length == 0 ? number : item.OpenPr;
        string sessions = repository.SessionBaseDir;

        return reason switch
        {
            "pr-counters" => "Failed to write invocation guard file: "
                + sessions
                + "/PullRequest_"
                + pullRequest
                + ".invocations",
            "env-unblocks" => "Failed to write env-unblock-attempts guard file: "
                + sessions
                + "/PullRequest_"
                + pullRequest
                + ".env-unblocks",
            "issue-counters" => "Failed to write invocation guard file: "
                + sessions
                + "/Issue_"
                + number
                + ".invocations",
            "fingerprint" => "Failed to compute fingerprint for PR #" + pullRequest + " in " + item.Repo,
            "issue-fingerprint" => "Failed to compute fingerprint for Issue #" + number + " in " + item.Repo,
            "session-dir" => "Failed to create session directory: " + sessions,
            "merge-state-file" => "Failed to write merge state file: "
                + sessions
                + "/PullRequest_"
                + pullRequest
                + ".unknown_merge_state",
            _ => "Failed to write CI state file: " + sessions + "/PullRequest_" + pullRequest + ".pending_ci",
        };
    }

    // pr_path_for_item's request, in its printf's order; null when a board cache entry holds a separator
    private IReadOnlyList<string>? PullRequestPathRequest(
        TickItem item,
        TickRepository repository,
        string mode,
        string plan
    )
    {
        TickBoardState board = this._parts.Board.State;
        string prefix = repository.RepoFull + "/";
        string? options = Entries(map: board.OptionIds, prefix: "");
        string? optionIds = Entries(map: board.ItemStatusOptionId, prefix: prefix);
        string? presence = Entries(map: board.ItemBoardPresence, prefix: prefix);

        if (options is null || optionIds is null || presence is null)
        {
            return null;
        }

        TickSettings s = this.Settings;

        return
        [
            .. this.RequestHead(item: item, repository: repository, mode: mode),
            s.GhItemFetchRetryAttempts,
            s.GhItemFetchRetryDelaySecs,
            s.GhUserRetryAttempts,
            s.GhUserRetryDelaySecs,
            s.FingerprintSchemaVersion,
            s.CiCheckTimeoutMinutes,
            s.UnknownMergeStateTimeoutMinutes,
            s.MaxPrIdleInvocations,
            s.MaxPrTotalInvocations,
            s.MaxIssueIdleInvocations,
            s.MaxIssueTotalInvocations,
            s.MaxPrEnvAutoUnblocks,
            s.OrchestratorImage,
            s.DiscordWebhook,
            FirstSet(s.DiscordWebhookBlockedPr, s.DiscordWebhookBlocked, s.DiscordWebhook),
            FirstSet(s.DiscordWebhookAwaitingApproval, s.DiscordWebhook),
            this.Ctype,
            this.Collate,
            board.ProjectId,
            board.ItemStatusFetched.GetValueOrDefault(repository.RepoFull) ?? "",
            optionIds,
            presence,
            Number(board.OptionIds.Count),
            options,
            board.RepoAutoMergeAllowed.GetValueOrDefault(item.Repo) ?? "",
            s.MaxSimplifyIterations,
            s.MaxCodeReviewIterations,
            s.MaxSecurityReviewIterations,
            s.MaxCoverageIterations,
            repository.RepoWorkDir,
            s.WhitelistedUsers,
            s.TrustedApps,
            s.PrCreatorLogin,
            s.GhCollaboratorsRetryAttempts,
            s.GhCollaboratorsRetryDelaySecs,
            this.Run.TrustedLoginsJson,
            plan,
        ];
    }

    // The item and where the tick runs, the request's first fields
    private IReadOnlyList<string> RequestHead(TickItem item, TickRepository repository, string mode)
    {
        TickSettings s = this.Settings;

        return
        [
            mode,
            item.Id,
            item.Repo,
            repository.RepoFull,
            repository.Owner,
            repository.SessionBaseDir,
            s.OrchestratorStateDir,
            s.OrchestratorCmd,
            s.OrchestratorCfwfMcpEndpoint,
            this.Run.GhMe,
            item.Priority,
        ];
    }

    // _discord_webhook_for: the first webhook that is set
    private static string FirstSet(params IReadOnlyList<string> values)
    {
        return values.FirstOrDefault(static value => value.Length != 0) ?? "";
    }

    // _pr_path_entries: each entry whose key starts with the prefix, key and value joined by a unit separator and ended
    // by a record separator; null when one holds either separator
    private static string? Entries(Dictionary<string, string> map, string prefix)
    {
        StringBuilder text = new();

        foreach ((string key, string value) in map)
        {
            if (!key.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal))
            {
                continue;
            }

            if (key.AsSpan().ContainsAny('\x1e', '\x1f') || value.AsSpan().ContainsAny('\x1e', '\x1f'))
            {
                return null;
            }

            text.Append(key).Append('\x1f').Append(value).Append('\x1e');
        }

        return text.ToString();
    }
}
