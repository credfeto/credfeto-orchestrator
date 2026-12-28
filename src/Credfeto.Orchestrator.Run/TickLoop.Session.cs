using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/podman's session_for_item (slice 128 of 128 of #252): run session's records built as bash built them, its
// 21-field answer taken as bash took it: the run-wide values handed back, the notices, the infra-failure accounting and
// the pre-flight SSH-auth stop. Returns 0 when main exits 0, null to go on to the next item and 1 when main returns 1
public sealed partial class TickLoop
{
    private async ValueTask<int?> SessionAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> records = await this.SessionRecordsAsync(
            item: item,
            repository: repository,
            cancellationToken: cancellationToken
        );
        IReadOnlyList<string> fields = await this._parts.Steps.SessionRunAnswerAsync(
            records: records,
            cancellationToken: cancellationToken
        ) ?? [];
        string container = "orchestrator-" + repository.Owner;

        await this.DieWhenStartedOnlyAsync(
            item: item,
            fields: fields,
            container: container,
            cancellationToken: cancellationToken
        );

        if (
            fields.Count != SessionAnswer.FieldCount
            || !StringComparer.Ordinal.Equals(x: fields[0], y: "session")
            || fields[1] is not ("completed" or "died" or "infra")
        )
        {
            return await this.SessionUnusableAsync(
                item: item,
                container: container,
                cancellationToken: cancellationToken
            );
        }

        await this.SessionNoticesAsync(
            item: item,
            repository: repository,
            fields: fields,
            cancellationToken: cancellationToken
        );

        return fields[1] switch
        {
            "completed" => 0,
            "died" => await this.SessionDiedAsync(
                item: item,
                repository: repository,
                fields: fields,
                cancellationToken: cancellationToken
            ),
            _ => await this.InfraFailureAsync(
                item: item,
                repository: repository,
                fields: fields,
                cancellationToken: cancellationToken
            ),
        };
    }

    // An answer of only "session started": the agent container started and the run stopped, so it is never run again
    private async ValueTask DieWhenStartedOnlyAsync(
        TickItem item,
        IReadOnlyList<string> fields,
        string container,
        CancellationToken cancellationToken
    )
    {
        if (
            fields.Count != 2
            || !StringComparer.Ordinal.Equals(x: fields[0], y: "session")
            || !StringComparer.Ordinal.Equals(x: fields[1], y: "started")
        )
        {
            return;
        }

        await this.RemoveSecretsAsync(container: container, cancellationToken: cancellationToken);

        throw new TickDiedException(
            $"{this.Settings.OrchestratorCmd} run session stopped after the agent container "
                + $"for {item.Type} #{item.Id} in {item.Repo} started - not running it again"
        );
    }

    // remove_podman_secrets: the container's three secrets removed, a warning when the tool gave no answer
    private async ValueTask RemoveSecretsAsync(string container, CancellationToken cancellationToken)
    {
        int status = this._parts.Steps.RemoveSecrets(command: this.Settings.OrchestratorCmd, container: container);

        if (SecretsRemoval.Warning(command: this.Settings.OrchestratorCmd, status: status) is { } warning)
        {
            await this.Log.WarnAsync(message: warning, cancellationToken: cancellationToken);
        }
    }

    // An answer that is not one of run session's: the secrets removed, a warning, an error counted and a record
    private async ValueTask<int?> SessionUnusableAsync(
        TickItem item,
        string container,
        CancellationToken cancellationToken
    )
    {
        await this.RemoveSecretsAsync(container: container, cancellationToken: cancellationToken);
        await this.Log.WarnAsync(
            message: this.Settings.OrchestratorCmd
                + " run session gave no usable answer for "
                + item.Type
                + " #"
                + item.Id
                + " in "
                + item.Repo
                + " - skipping this item for now",
            cancellationToken: cancellationToken
        );
        ++this.Counters.Error;
        this.Record(item: item, reason: "the tool's session run gave no usable answer - skipping this item for now");

        return null;
    }

    private async ValueTask<int?> SessionDiedAsync(
        TickItem item,
        TickRepository repository,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        await this._parts.Notices.SessionDiedAsync(
            repository: repository,
            itemType: item.Type,
            itemId: item.Id,
            fields: fields,
            cancellationToken: cancellationToken
        );

        throw new TickDiedException(fields[8]);
    }

    // The values handed back and the slow-pull, permission-denials and session-stalled notices
    private async ValueTask SessionNoticesAsync(
        TickItem item,
        TickRepository repository,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        if (StringComparer.Ordinal.Equals(x: fields[2], y: "1"))
        {
            this.Run.ImagePulledThisRun = true;
        }

        if (fields[3].Length != 0)
        {
            this.Run.AgentContainerMemory = fields[3];
        }

        if (fields[15].Length != 0)
        {
            await this._parts.Notices.SlowPullAsync(
                owner: repository.Owner,
                seconds: fields[15],
                baseline: fields[16],
                cancellationToken: cancellationToken
            );
        }

        if (fields[13].Length != 0)
        {
            await this._parts.Notices.PermissionDenialsAsync(
                repository: repository,
                itemType: item.Type,
                itemId: item.Id,
                first: fields[13],
                second: fields[14],
                cancellationToken: cancellationToken
            );
        }

        if (StringComparer.Ordinal.Equals(x: fields[17], y: "1"))
        {
            await this._parts.Notices.SessionStalledAsync(
                repository: repository,
                itemType: item.Type,
                itemId: item.Id,
                first: fields[18],
                second: fields[19],
                third: fields[20],
                cancellationToken: cancellationToken
            );
        }
    }

    // An agent container that failed before Claude started: counted (a Blocked write for a blocked one), recorded, and
    // after a GitHub SSH-auth refusal the rest of the tick skipped
    private async ValueTask<int?> InfraFailureAsync(
        TickItem item,
        TickRepository repository,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        ++this.Counters.InfraFailure;

        if (StringComparer.Ordinal.Equals(x: fields[4], y: "blocked"))
        {
            await this._parts.Blocked.ApplyWithReasonAsync(
                repository: repository,
                itemType: item.Type,
                itemId: item.Id,
                itemRepo: item.Repo,
                reason: fields[6],
                cancellationToken: cancellationToken
            );
            ++this.Counters.Blocked;
        }
        else
        {
            ++this.Counters.Error;
        }

        this.Record(item: item, reason: fields[5]);

        if (!StringComparer.Ordinal.Equals(x: fields[7], y: "1"))
        {
            return null;
        }

        await this.Log.WarnAsync(
            message: "pre-flight git SSH auth failed - treating as a likely GitHub outage, "
                + "skipping the rest of this tick",
            cancellationToken: cancellationToken
        );

        if (this.Counters.InfraFailure <= 1)
        {
            return 0;
        }

        await this.Log.WarnAsync(
            message: Number(this.Counters.InfraFailure - 1)
                + " earlier item(s) had an agent container fail before Claude started - exiting non-zero so the unit's"
                + " OnFailure= handler reports it",
            cancellationToken: cancellationToken
        );

        return 1;
    }

    // session_for_item's NAME=value records, in its printf's order
    private async ValueTask<IReadOnlyList<string>> SessionRecordsAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        TickOwnerToken token = this._parts.Steps.OwnerToken(
            configDirectory: this.Settings.ConfigDirectory,
            owner: repository.Owner
        );

        if (token.Problem.Length != 0)
        {
            await this.Log.WarnAsync(
                message: "Token file "
                    + token.File
                    + " is unsafe ("
                    + token.Problem
                    + ") - expected a regular file you own with permissions 600; skipping",
                cancellationToken: cancellationToken
            );
        }

        string fingerprintTrusted = await this.TrustedLoginsAsync(
            repository: repository,
            cancellationToken: cancellationToken
        ) ?? "";
        bool issue = StringComparer.Ordinal.Equals(x: item.Type, y: ISSUE);
        string planIssue = issue ? item.Id : item.OriginalIssueId;
        string planApproved =
            planIssue.Length == 0
                ? ""
                : Bool(
                    await this._parts.Board.PlanApprovedAsync(
                        repository: repository,
                        itemRepo: repository.RepoFull,
                        itemId: planIssue,
                        cancellationToken: cancellationToken
                    )
                );
        TickSessionValues values = new(
            Item: item,
            Repository: repository,
            OwnerToken: token.Token,
            TrustedUsers: TrustedUsers.From(
                trustedLogins: item.TrustedLogins,
                trustedAppsJson: TrustedAppsJson(this.Settings)
            ),
            FingerprintTrusted: fingerprintTrusted,
            PlanApproved: planApproved,
            PullRequestHead: issue ? "" : item.PrField(HEAD_SHA)
        );

        return
        [
            .. this.SessionContextRecords(values),
            .. this.SessionLimitRecords(),
            .. this.SessionItemRecords(values),
        ];
    }

    private IEnumerable<string> SessionContextRecords(TickSessionValues values)
    {
        TickItem item = values.Item;
        TickRepository repository = values.Repository;
        TickSettings s = this.Settings;

        return
        [
            "ITEM_TYPE=" + item.Type,
            "ITEM_ID=" + item.Id,
            "ITEM_REPO=" + item.Repo,
            "REPO_FULL=" + repository.RepoFull,
            "OWNER=" + repository.Owner,
            "ORCHESTRATOR_CMD=" + s.OrchestratorCmd,
            "CTYPE=" + this.Ctype,
            "COLLATE=" + this.Collate,
            "REPO_WORK_DIR=" + repository.RepoWorkDir,
            "RULES_DIR=" + repository.RulesDir,
            "SESSION_BASE_DIR=" + repository.SessionBaseDir,
            "CLAUDE_STATE_DIR=" + repository.ClaudeStateDir,
            "ORCHESTRATOR_CACHE_DIR=" + repository.OrchestratorCacheDir,
            "ORCHESTRATOR_STATE_DIR=" + s.OrchestratorStateDir,
            "XDG_RUNTIME_DIR=" + (this._context.Variable("XDG_RUNTIME_DIR") ?? ""),
            "HOME=" + (this._context.Variable("HOME") ?? ""),
            "SECRET_FILES_DIR=" + s.SecretFilesDir,
            "SECRET_FILES_LOCAL_DIR=" + s.SecretFilesLocalDir,
            "SECRET_FILES_NEVER_SECRET=" + string.Join(separator: '\n', values: s.SecretFilesNeverSecret),
            "CONTAINER_REPO_PATH=" + s.ContainerRepoPath,
            "CONTAINER_RULES_PATH=" + s.ContainerRulesPath,
            "CONTAINER_SCRATCH_PATH=" + s.ContainerScratchPath,
            "PRECHECK_CONTAINER_LOG=" + s.PrecheckContainerLog,
            "PRECHECK_SESSION_LOG=" + item.PrecheckSessionLog,
            "ORCHESTRATOR_IMAGE=" + s.OrchestratorImage,
            "ORCHESTRATOR_IMAGE_PULLED_THIS_RUN=" + (this.Run.ImagePulledThisRun ? "1" : "0"),
            "AGENT_TIMEOUT_SECS=" + s.AgentTimeoutSecs,
            "AGENT_TIMEOUT_MINUTES=" + s.AgentTimeoutMinutes,
            "AGENT_CONTAINER_KILL_AFTER=" + s.AgentContainerKillAfter,
            "PODMAN_CGROUP_PARENT=" + this.Run.PodmanCgroupParent,
            "SSH_AUTH_SOCK=" + (this._context.Variable("SSH_AUTH_SOCK") ?? ""),
            "AGENT_CONTAINER_MEMORY=" + this.Run.AgentContainerMemory,
            "ORCHESTRATOR_CONTAINER_MEMORY=" + s.OrchestratorContainerMemory,
            "ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB=" + s.OrchestratorContainerMemoryReserveMb,
            "CONTAINER_MEMORY_RESERVE_DEFAULT_MB=" + s.ContainerMemoryReserveDefaultMb,
            "CONTAINER_MEMORY_RESERVE_PERCENT=" + s.ContainerMemoryReservePercent,
            "CONTAINER_MEMORY_FLOOR_MB=" + s.ContainerMemoryFloorMb,
            "CONTAINER_MEMORY_FALLBACK=" + s.ContainerMemoryFallback,
            "HOST_MEMINFO_PATH=" + s.HostMeminfoPath,
            "GIT_SIGNING_KEY=" + s.GitSigningKey,
            "GIT_USER_NAME=" + s.GitUserName,
            "GIT_USER_EMAIL=" + s.GitUserEmail,
            "GH_HOST=" + s.GhHost,
            "CLAUDE_CODE_AUTO_COMPACT_WINDOW=" + s.ClaudeCodeAutoCompactWindow,
            "CODEGRAPH_INIT_TIMEOUT_SECS=" + s.CodegraphInitTimeoutSecs,
            "OWNER_TOKEN=" + values.OwnerToken,
            "GH_ENTERPRISE_TOKEN=" + s.GhEnterpriseToken,
            "KB_MCP_TOKEN=" + s.KbMcpToken,
            "PROMPT=" + item.Prompt,
            "CLAUDE_MD=" + item.ClaudeMd,
        ];
    }

    private IEnumerable<string> SessionLimitRecords()
    {
        TickSettings s = this.Settings;

        return
        [
            "MAX_PROMPT_CHARS=" + s.MaxPromptChars,
            "TRANSCRIPT_ITEM_RETENTION_DAYS=" + s.TranscriptItemRetentionDays,
            "PULL_DURATION_HISTORY_SIZE=" + s.PullDurationHistorySize,
            "PULL_DURATION_THRESHOLD_MULTIPLIER=" + s.PullDurationThresholdMultiplier,
            "PULL_DURATION_MIN_SAMPLES=" + s.PullDurationMinSamples,
            "PREFLIGHT_GITHUB_SSH_AUTH_TEXT=" + s.PreflightGithubSshAuthText,
            "TOOL_DENIAL_MENTION=" + string.Join(separator: '|', values: s.ToolDenialMentionPatterns),
            "TOOL_DENIED_GIVE_UP=" + string.Join(separator: '|', values: s.ToolDeniedGiveUpPatterns),
            "TOOL_DENIED_WORKAROUND=" + string.Join(separator: '|', values: s.ToolDeniedWorkaroundPatterns),
            "TOOL_DENIED_NEGATED=" + string.Join(separator: '|', values: s.ToolDeniedNegatedWorkaroundPatterns),
            "CLEAN_REVIEW=" + string.Join(separator: '|', values: s.CleanReviewPatterns),
            "REVIEW_FINDINGS=" + string.Join(separator: '|', values: s.ReviewFindingsPatterns),
            "REVIEW_FINDINGS_NEGATED=" + string.Join(separator: '|', values: s.ReviewFindingsNegatedPatterns),
            "REVIEW_RESULT_CLEAN_MARKER=" + s.ReviewResultCleanMarker,
            "REVIEW_RESULT_FINDINGS_MARKER=" + s.ReviewResultFindingsMarker,
            "RATE_LIMIT_RESUME_BUFFER_SECS=" + s.RateLimitResumeBufferSecs,
            "MAX_CONSECUTIVE_INFRA_FAILURES=" + s.MaxConsecutiveInfraFailures,
            "PREFLIGHT_FAILURES_BEFORE_SKIP=" + s.PreflightFailuresBeforeSkip,
        ];
    }

    private IEnumerable<string> SessionItemRecords(TickSessionValues values)
    {
        TickItem item = values.Item;
        TickSettings s = this.Settings;
        TickBoardState board = this._parts.Board.State;
        string options = string.Concat(
            board.OptionIds.Select(static option => option.Key + "\x1f" + option.Value + "\x1e")
        );

        return
        [
            "ITEM_HEAD_SHA=" + item.ItemHeadSha,
            "CHECKOUT_BRANCH=" + (item.DirtyBranch.Length == 0 ? item.ItemBranch : item.DirtyBranch),
            "PR_IDLE_ADVANCE=" + item.PrIdleAdvance,
            "PR_INVOCATION_TOTAL=" + this.Run.PrInvocationTotal,
            "PR_INVOCATION_IDLE=" + this.Run.PrInvocationIdle,
            "MAX_PR_IDLE_INVOCATIONS=" + s.MaxPrIdleInvocations,
            "PR_JSON=" + item.PrJson,
            "TRUSTED_LOGINS=" + item.TrustedLogins,
            "TRUSTED_USERS=" + values.TrustedUsers,
            "FINGERPRINT_TRUSTED=" + values.FingerprintTrusted,
            "PR_REVIEW_COMMENTS=" + item.PrReviewComments,
            "PR_ISSUE_COMMENTS=" + item.PrIssueComments,
            "GH_ME=" + this.Run.GhMe,
            "PR_REQUIRED_CHECKS=" + item.PrRequiredChecks,
            "PR_BASE_REQUIRES_CHECKS=" + item.PrBaseRequiresChecks,
            "PR_HEAD_SHA=" + values.PullRequestHead,
            "PR_CREATOR_LOGIN=" + s.PrCreatorLogin,
            "GH_ITEM_FETCH_RETRY_ATTEMPTS=" + s.GhItemFetchRetryAttempts,
            "GH_ITEM_FETCH_RETRY_DELAY_SECS=" + s.GhItemFetchRetryDelaySecs,
            "CFWF_MCP_URL=" + s.OrchestratorCfwfMcpEndpoint,
            "WF_PROJECT_ID=" + board.ProjectId,
            "WF_STATUS_FIELD_ID=" + board.StatusFieldId,
            "WF_OPTION_IDS=" + options,
            "ORIGINAL_ISSUE_ID=" + item.OriginalIssueId,
            "PLAN_APPROVED=" + values.PlanApproved,
            "ISSUE_IDLE_ADVANCE=" + item.IssueIdleAdvance,
            "ISSUE_INVOCATION_TOTAL=" + this.Run.IssueInvocationTotal,
            "ISSUE_INVOCATION_IDLE=" + this.Run.IssueInvocationIdle,
            "FINGERPRINT_SCHEMA_VERSION=" + s.FingerprintSchemaVersion,
        ];
    }
}
