using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/work-item's work_precheck_for_item and work_prompts_for_item (slice 128 of 128 of #252): the pre-commit pre-check
// on the conditions bash checked, then run work-prompts and the board sync
public sealed partial class TickLoop
{
    private async ValueTask<bool> PrecheckAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        item.PrecheckSection = "";
        item.PrecheckSessionLog = "";
        TickPrecheck? precheck = await this.RunPrecheckAsync(
            item: item,
            repository: repository,
            cancellationToken: cancellationToken
        );

        if (precheck is null)
        {
            return true;
        }

        item.PrecheckSection = precheck.Section;
        item.PrecheckSessionLog = precheck.SessionLog;

        if (!precheck.RestoreFailed)
        {
            return true;
        }

        await this.Log.WarnAsync(
            message: "Skipping "
                + item.Type
                + " #"
                + item.Id
                + " in "
                + item.Repo
                + ": the checkout could not be put back after the pre-check - retrying next tick",
            cancellationToken: cancellationToken
        );
        ++this.Counters.Error;
        this.Record(
            item: item,
            reason: "checkout could not be put back after the pre-check - skipping this item for now"
        );

        return false;
    }

    // An issue with an approved plan is checked against origin/main; a pull request on a clean, current branch that
    // is not taking the dependency prompt is checked at its head
    private async ValueTask<TickPrecheck?> RunPrecheckAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        if (item.DirtyBranch.Length != 0)
        {
            return null;
        }

        if (StringComparer.Ordinal.Equals(x: item.Type, y: ISSUE))
        {
            return StringComparer.Ordinal.Equals(x: item.PlanApprovedOrLater, y: "true")
                ? await this._parts.Checks.PrecheckAsync(
                    repository: repository,
                    kind: "main",
                    key: "main",
                    sha: this._parts.Steps.OriginMain(repository.RepoWorkDir),
                    itemType: item.Type,
                    itemId: item.Id,
                    cancellationToken: cancellationToken
                )
                : null;
        }

        if (
            StringComparer.Ordinal.Equals(x: item.MergeState, y: "BEHIND")
            || StringComparer.Ordinal.Equals(x: item.MergeState, y: "DIRTY")
            || this.DependencyPrompt(item)
        )
        {
            return null;
        }

        return await this._parts.Checks.PrecheckAsync(
            repository: repository,
            kind: "pr",
            key: "PullRequest_" + item.Id,
            sha: item.PrField(HEAD_SHA),
            itemType: item.Type,
            itemId: item.Id,
            cancellationToken: cancellationToken
        );
    }

    // pr_should_use_dependency_prompt on the pull request's answers
    private bool DependencyPrompt(TickItem item)
    {
        return this._parts.Checks.ShouldUseDependencyPrompt(
            dependencyBranch: item.PrField(DEPENDENCY_BRANCH),
            routing: item.PrRouting,
            pullRequestJson: item.PrJson,
            unaddressedComment: StringComparer.Ordinal.Equals(x: item.PrHasUnaddressedComment, y: "true")
        );
    }

    private async ValueTask<bool> WorkPromptsAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        bool pullRequest = StringComparer.Ordinal.Equals(x: item.Type, y: PULL_REQUEST);
        bool dependencyPr = pullRequest && this.DependencyPrompt(item);
        bool dependencyBranch =
            pullRequest && StringComparer.Ordinal.Equals(x: item.PrField(DEPENDENCY_BRANCH), y: "true");
        TickSettings s = this.Settings;
        IReadOnlyList<string>? answer = await this.WorkStepAsync(
            item: item,
            repository: repository,
            step: "work-prompts",
            values: 4,
            records:
            [
                "board-record=repo-full=" + repository.RepoFull,
                "board-record=board=" + Bool(this._parts.Board.State.ProjectId.Length != 0),
                .. s.WfStatusOrder.Select(static status => "board-record=wf-status=" + status),
                .. pullRequest
                    ? this.ReviewRecords(item)
                    : ["pr-json=", "review-comments=", "issue-comments=", "next-phase="],
                "container-repo=" + s.ContainerRepoPath,
                "container-ai-instructions=" + item.ContainerAiInstructions,
                "trusted=" + item.TrustedLogins,
                "dirty-branch=" + item.DirtyBranch,
                "background-stall=" + item.BackgroundStall,
                "precheck-section=" + item.PrecheckSection,
                "plan-approved=" + item.PlanApprovedOrLater,
                "merge-state=" + item.MergeState,
                "branch=" + item.BranchName,
                "dependency-pr=" + Bool(dependencyPr),
                "dependency-branch=" + Bool(dependencyBranch),
                "me=" + this.Run.GhMe,
                "comment-max=" + s.PrUnaddressedCommentMaxChars,
                "comments-max=" + s.PrUnaddressedCommentsMaxChars,
            ],
            cancellationToken: cancellationToken
        );

        if (answer is null || !StringComparer.Ordinal.Equals(x: answer[1], y: "continue"))
        {
            return false;
        }

        item.Prompt = answer[7];
        item.ClaudeMd = answer[8];

        await this.PromptsBoardAsync(
            item: item,
            repository: repository,
            notStarted: StringComparer.Ordinal.Equals(x: answer[10], y: "1"),
            cancellationToken: cancellationToken
        );

        return true;
    }

    // A pull request takes its card's status from its linked issues; an issue whose plan has not started is moved to
    // Not Started
    private ValueTask PromptsBoardAsync(
        TickItem item,
        TickRepository repository,
        bool notStarted,
        CancellationToken cancellationToken
    )
    {
        if (StringComparer.Ordinal.Equals(x: item.Type, y: PULL_REQUEST))
        {
            return this._parts.Board.SyncPullRequestFromLinkedIssuesAsync(
                repository: repository,
                pullRequest: item.Id,
                firstTouch: StringComparer.Ordinal.Equals(x: item.PrFirstTouch, y: "true"),
                cancellationToken: cancellationToken
            );
        }

        return notStarted
            ? this._parts.Board.UpdateStatusAsync(
                repository: repository,
                itemType: item.Type,
                number: item.Id,
                statusName: "Not Started",
                cancellationToken: cancellationToken
            )
            : ValueTask.CompletedTask;
    }

    // The review pipeline's markers and budgets and the pull request's values
    private IReadOnlyList<string> ReviewRecords(TickItem item)
    {
        TickSettings s = this.Settings;

        return
        [
            "review-record=round-marker-simplify=" + s.RoundMarkerSimplify,
            "review-record=round-marker-code-review=" + s.RoundMarkerCodeReview,
            "review-record=round-marker-security-review=" + s.RoundMarkerSecurityReview,
            "review-record=round-marker-coverage=" + s.RoundMarkerCoverage,
            "review-record=review-result-clean-marker=" + s.ReviewResultCleanMarker,
            "review-record=review-result-findings-marker=" + s.ReviewResultFindingsMarker,
            "review-record=max-simplify-iterations=" + s.MaxSimplifyIterations,
            "review-record=simplify-thrash-limit=" + s.SimplifyThrashLimit,
            "review-record=max-code-review-iterations=" + s.MaxCodeReviewIterations,
            "review-record=max-security-review-iterations=" + s.MaxSecurityReviewIterations,
            "review-record=max-coverage-iterations=" + s.MaxCoverageIterations,
            "review-record=min-review-convergence-rounds=" + s.MinReviewConvergenceRounds,
            "pr-json=" + item.PrJson,
            "review-comments=" + item.PrReviewComments,
            "issue-comments=" + item.PrIssueComments,
            "next-phase=" + item.PrNextPhase,
        ];
    }

    private static string Bool(bool value)
    {
        return value ? "true" : "false";
    }
}
