using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/work-item's work_block_for_item and its steps (slice 128 of 128 of #252): each step's records built as bash built
// them, its answer taken as _work_step took it (the counts, the statuses recorded, the repository unmarked, a die),
// with the pre-flight park, the board discovery, the start notice, the Blocked writes, the trusted logins, the
// pre-commit pre-check and the board sync between them
public sealed partial class TickLoop
{
    // The answer's head: the step, verdict, errors, unchanged, Blocked, unmark and message
    private const int WORK_HEAD = 7;

    private const int HEAD_SHA = 5;

    private const int HEAD_BRANCH = 3;

    private const int CROSS_REPOSITORY = 6;

    private const int TITLE = 4;

    private const int COMMENTS = 7;

    private const int DEPENDENCY_BRANCH = 8;

    private async ValueTask<bool> WorkBlockAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        if (!await this.WorkPrepareAsync(item: item, repository: repository, cancellationToken: cancellationToken))
        {
            return false;
        }

        if (
            await this._parts.Checks.PreflightFailureStillAppliesAsync(
                repository: repository,
                itemType: item.Type,
                itemId: item.Id,
                headSha: item.ItemHeadSha,
                cancellationToken: cancellationToken
            )
        )
        {
            ++this.Counters.Unchanged;
            this.Record(
                item: item,
                reason: "pre-flight failed on this image and branch head - waiting for a new image or commit"
            );

            return false;
        }

        if (!await this.WorkReadyAsync(item: item, repository: repository, cancellationToken: cancellationToken))
        {
            return false;
        }

        await this.DiscoverAsync(repository: repository, cancellationToken: cancellationToken);

        return await this.WorkStartAsync(item: item, repository: repository, cancellationToken: cancellationToken)
            && await this.RequireTrustedLoginsAsync(
                item: item,
                repository: repository,
                cancellationToken: cancellationToken
            )
            && await this.PrecheckAsync(item: item, repository: repository, cancellationToken: cancellationToken)
            && await this.WorkPromptsAsync(item: item, repository: repository, cancellationToken: cancellationToken);
    }

    // _work_step: the step's answer with at least the values asked for, its counts, records and unmark applied; null
    // (warned, counted and recorded) when it gave no usable answer
    private async ValueTask<IReadOnlyList<string>?> WorkStepAsync(
        TickItem item,
        TickRepository repository,
        string step,
        int values,
        IReadOnlyList<string> records,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> request =
        [
            "tool=" + this.Settings.OrchestratorCmd,
            "type=" + item.Type,
            "id=" + item.Id,
            "repo=" + item.Repo,
            "owner=" + repository.Owner,
            "checkout=" + repository.RepoWorkDir,
            "sessions=" + repository.SessionBaseDir,
            "ctype=" + this.Ctype,
            "collate=" + this.Collate,
            "mcp-url=" + this.Settings.OrchestratorCfwfMcpEndpoint,
            .. records,
        ];
        IReadOnlyList<string> answer = await this._parts.Steps.WorkStepAnswerAsync(
            step: step,
            records: request,
            cancellationToken: cancellationToken
        ) ?? [];

        if (!IsWorkAnswer(answer: answer, step: step, values: values))
        {
            await this.WorkStepUnusableAsync(item: item, step: step, cancellationToken: cancellationToken);

            return null;
        }

        if (StringComparer.Ordinal.Equals(x: answer[1], y: "died"))
        {
            throw new TickDiedException(answer[6]);
        }

        this.Counters.Error += answer[2][0] - '0';
        this.Counters.Unchanged += answer[3][0] - '0';
        this.Counters.Blocked += answer[4][0] - '0';

        foreach (string recorded in answer.Skip(values + WORK_HEAD))
        {
            this.Record(item: item, reason: recorded);
        }

        bool always = StringComparer.Ordinal.Equals(x: answer[5], y: "always");

        if (always || StringComparer.Ordinal.Equals(x: answer[5], y: "new") && !item.RepoActiveBefore)
        {
            this.UnmarkRepo(item.Repo);
        }

        return answer;
    }

    // At least values + 7 fields, the step's name first, then the verdict and the counts [0-9], [01] and [01]
    private async ValueTask WorkStepUnusableAsync(TickItem item, string step, CancellationToken cancellationToken)
    {
        await this.Log.WarnAsync(
            message: this.Settings.OrchestratorCmd
                + " run "
                + step
                + " gave no usable answer for "
                + item.Type
                + " #"
                + item.Id
                + " in "
                + item.Repo
                + " - skipping this item for now",
            cancellationToken: cancellationToken
        );
        ++this.Counters.Error;
        this.Record(item: item, reason: "the tool gave no usable answer - skipping this item for now");
    }

    private static bool IsFlag(string text)
    {
        return StringComparer.Ordinal.Equals(x: text, y: "0") || StringComparer.Ordinal.Equals(x: text, y: "1");
    }

    private static bool IsWorkAnswer(IReadOnlyList<string> answer, string step, int values)
    {
        return answer.Count >= values + WORK_HEAD
            && StringComparer.Ordinal.Equals(x: answer[0], y: step)
            && answer[2] is { Length: 1 } errors
            && errors[0] is >= '0' and <= '9'
            && IsFlag(answer[3])
            && IsFlag(answer[4]);
    }

    // run work-prepare: the run's registry caches and trusted logins handed back, then the item's branch values
    private async ValueTask<bool> WorkPrepareAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        TickSettings s = this.Settings;
        IReadOnlyList<string>? answer = await this.WorkStepAsync(
            item: item,
            repository: repository,
            step: "work-prepare",
            values: 9,
            records:
            [
                .. s.GithubRegistryOwners.Select(static entry => "registry-owner=" + entry),
                .. s.GithubRegistryComponents.Select(static entry => "component=" + entry),
                .. s.GithubHealthSeriousImpacts.Select(static entry => "serious-impact=" + entry),
                .. s.GithubHealthOutageStatuses.Select(static entry => "outage-status=" + entry),
                .. PrepareItemRecords(item),
                "status-url=" + s.GithubStatusEndpoint,
                "incident-state=" + this.Run.GitHubPackagesIncidentState,
                "incident-name=" + this.Run.GitHubPackagesIncidentName,
                "container=" + (this.Run.ContainerRepositoryCache.GetValueOrDefault(item.Repo) ?? ""),
                "autostash-prefix=" + s.AutostashMessagePrefix,
                "autostash-keep=" + s.AutostashKeep,
                "trusted=" + this.Run.TrustedLoginsJson,
                "whitelist=" + s.WhitelistedUsers,
                "creator=" + s.PrCreatorLogin,
                "apps=" + s.TrustedApps,
                "collaborator-attempts=" + s.GhCollaboratorsRetryAttempts,
                "collaborator-delay=" + s.GhCollaboratorsRetryDelaySecs,
                "fetch-attempts=" + s.GhItemFetchRetryAttempts,
                "fetch-delay=" + s.GhItemFetchRetryDelaySecs,
                "schema-version=" + s.FingerprintSchemaVersion,
                "items-json=" + this._queueJson,
            ],
            cancellationToken: cancellationToken
        );

        if (answer is null)
        {
            return false;
        }

        this.TakePrepareCaches(item: item, answer: answer);

        if (!StringComparer.Ordinal.Equals(x: answer[1], y: "continue"))
        {
            return false;
        }

        item.MergeState = answer[7];
        item.BranchName = answer[8];
        item.DirtyBranch = answer[9];
        item.ItemBranch = answer[10];
        item.ItemHeadSha = answer[11];

        return true;
    }

    // The run-wide values work-prepare hands back whatever its verdict
    private void TakePrepareCaches(TickItem item, IReadOnlyList<string> answer)
    {
        this.Run.GitHubPackagesIncidentState = answer[12];
        this.Run.GitHubPackagesIncidentName = answer[13];

        if (answer[14].Length != 0)
        {
            this.Run.ContainerRepositoryCache[item.Repo] = answer[14];
        }

        if (answer[15].Length != 0)
        {
            this.Run.TrustedLoginsJson = answer[15];
        }
    }

    // The pull request's merge state, branch, fork flag, unaddressed comment, JSON and labels; an Issue's empty ones
    private static IReadOnlyList<string> PrepareItemRecords(TickItem item)
    {
        if (!StringComparer.Ordinal.Equals(x: item.Type, y: PULL_REQUEST))
        {
            return ["merge-state=", "pr-json="];
        }

        List<string> records =
        [
            "merge-state=" + item.PrMergeState,
            "head-branch=" + item.PrField(HEAD_BRANCH),
            "cross-repository=" + item.PrField(CROSS_REPOSITORY),
            "unaddressed=" + item.PrHasUnaddressedComment,
            "pr-json=" + item.PrJson,
        ];

        if (item.PrLabels.Count == 2 && StringComparer.Ordinal.Equals(x: item.PrLabels[0], y: "true"))
        {
            records.Add("labels-known=true");
            records.Add("label-names=" + item.PrLabels[1]);
        }

        return records;
    }

    // run work-ready: the rate-limited owner reported once a run, a missing .ai-instructions Blocked
    private async ValueTask<bool> WorkReadyAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string>? answer = await this.WorkStepAsync(
            item: item,
            repository: repository,
            step: "work-ready",
            values: 1,
            records: ["state-dir=" + this.Settings.OrchestratorStateDir, "rules=" + repository.RulesDir],
            cancellationToken: cancellationToken
        );

        switch (answer?[1])
        {
            case "continue":
                item.AiInstructions = answer[7];

                return true;
            case "rate-limited" when this.Run.ReportedRateLimited.Add(repository.Owner):
                await this.Log.InfoAsync(
                    message: "Owner " + repository.Owner + " is rate-limited - skipping all actionable items",
                    cancellationToken: cancellationToken
                );

                break;
            case "no-instructions":
                await this._parts.Blocked.ApplyWithReasonAsync(
                    repository: repository,
                    itemType: item.Type,
                    itemId: item.Id,
                    itemRepo: item.Repo,
                    reason: answer[7],
                    cancellationToken: cancellationToken
                );

                break;
        }

        return false;
    }

    // run work-start: the invocation counters, the start notice and a runaway item's Blocked write
    private async ValueTask<bool> WorkStartAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        TickSettings s = this.Settings;
        IReadOnlyList<string>? answer = await this.WorkStepAsync(
            item: item,
            repository: repository,
            step: "work-start",
            values: 7,
            records:
            [
                "ai-instructions=" + item.AiInstructions,
                "max-pr-total=" + s.MaxPrTotalInvocations,
                "max-issue-total=" + s.MaxIssueTotalInvocations,
                "rules=" + repository.RulesDir,
                "container-repo=" + s.ContainerRepoPath,
                "container-rules=" + s.ContainerRulesPath,
            ],
            cancellationToken: cancellationToken
        );

        if (answer?[1] is not ("continue" or "runaway"))
        {
            return false;
        }

        bool pullRequest = StringComparer.Ordinal.Equals(x: item.Type, y: PULL_REQUEST);
        this.SetInvocationCounts(pullRequest: pullRequest, total: answer[7], idle: answer[8]);
        item.ContainerAiInstructions = answer[10];
        item.BackgroundStall = answer[11];
        item.PrFirstTouch = answer[12];
        await this._parts.Notices.WorkItemAsync(
            repository: repository,
            kind: "start",
            itemType: item.Type,
            itemId: item.Id,
            title: pullRequest ? item.PrField(TITLE) : item.IssueField(1),
            priority: item.Priority,
            branch: item.BranchName,
            progress: "Running",
            overall: answer[9],
            commentsJson: pullRequest ? item.PrField(COMMENTS) : "",
            cancellationToken: cancellationToken
        );

        if (StringComparer.Ordinal.Equals(x: answer[1], y: "continue"))
        {
            return true;
        }

        await this.Log.WarnAsync(message: answer[6], cancellationToken: cancellationToken);
        await this._parts.Blocked.ApplyWithReasonAsync(
            repository: repository,
            itemType: item.Type,
            itemId: item.Id,
            itemRepo: item.Repo,
            reason: answer[13],
            cancellationToken: cancellationToken
        );

        return false;
    }

    // set_invocation_counts
    private void SetInvocationCounts(bool pullRequest, string total, string idle)
    {
        if (pullRequest)
        {
            this.Run.PrInvocationTotal = total;
            this.Run.PrInvocationIdle = idle;
        }
        else
        {
            this.Run.IssueInvocationTotal = total;
            this.Run.IssueInvocationIdle = idle;
        }
    }

    // require_trusted_logins: get_trusted_logins (the repository's cache, else a read that is cached)
    private async ValueTask<bool> RequireTrustedLoginsAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        string? logins = await this.TrustedLoginsAsync(repository: repository, cancellationToken: cancellationToken);

        if (logins is not null)
        {
            item.TrustedLogins = logins;

            return true;
        }

        await this.Log.WarnAsync(
            message: "Failed to fetch trusted collaborators for " + item.Repo + " - skipping this item for now",
            cancellationToken: cancellationToken
        );
        ++this.Counters.Error;

        return false;
    }

    // get_trusted_logins: the cache, else the read, cached when it gave a list
    private async ValueTask<string?> TrustedLoginsAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        if (this.Run.TrustedLoginsJson.Length != 0)
        {
            return this.Run.TrustedLoginsJson;
        }

        string? logins = await this._parts.Checks.TrustedLoginsAsync(
            repository: repository,
            cancellationToken: cancellationToken
        );

        if (string.IsNullOrEmpty(logins))
        {
            return null;
        }

        this.Run.TrustedLoginsJson = logins;

        return logins;
    }
}
