using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What oneshot sends run work-prompts (slice 127 of 128 of #252): the item's context; the records both CLAUDE.md
// builders are given before the item's own (the repository, whether it has a board and the board's statuses) and the
// pull request builder's review settings, each as lib/prompts sent them; where the container sees the checkout and the
// .ai-instructions file; the trusted logins, the dirty branch, the background-stall flag and the pre-check's section;
// for an Issue whether its plan is approved or later; for a pull request its merge state, branch, dependency flags,
// next phase, JSON, review and issue comments, the bot's login, and the unaddressed comments' caps
[DebuggerDisplay("{Context.Named}")]
public sealed record WorkPromptsRequest(
    WorkContext Context,
    IReadOnlyList<string> BoardRecords,
    IReadOnlyList<string> ReviewRecords,
    string ContainerRepository,
    string Instructions,
    string TrustedLogins,
    string Dirty,
    string BackgroundStall,
    string PrecheckSection,
    string PlanApproved,
    WorkPromptsPullRequest PullRequest
)
{
    private const string BOARD = "board-record";

    private const string REVIEW = "review-record";

    public static WorkPromptsRequest? Read(WorkRecords records)
    {
        WorkContext? context = WorkContext.Read(records);
        string?[] texts =
        [
            records.Text("container-repo"),
            records.Text("container-ai-instructions"),
            records.Text("trusted"),
            records.Text("dirty-branch"),
            records.Text("background-stall"),
            records.Text("precheck-section"),
            records.Text("plan-approved"),
        ];
        WorkPromptsPullRequest? pullRequest = WorkPromptsPullRequest.Read(records);

        return
            context is not null
            && pullRequest is not null
            && texts
                is [{ } repository, { } instructions, { } trusted, { } dirty, { } stall, { } precheck, { } approved]
            ? new(
                Context: context,
                BoardRecords: records.All(BOARD),
                ReviewRecords: records.All(REVIEW),
                ContainerRepository: repository,
                Instructions: instructions,
                TrustedLogins: trusted,
                Dirty: dirty,
                BackgroundStall: stall,
                PrecheckSection: precheck,
                PlanApproved: approved,
                PullRequest: pullRequest
            )
            : null;
    }
}
