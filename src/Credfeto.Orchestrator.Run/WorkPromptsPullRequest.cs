using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The pull request's part of run work-prompts' request (slice 127 of 128 of #252), empty for an Issue: its merge state,
// branch, whether it takes the dependency prompt and has a dependency branch, its next phase, JSON, review and issue
// comments, the bot's login, and the unaddressed comments' caps (per comment and in all)
[DebuggerDisplay("Branch={Branch}")]
public sealed record WorkPromptsPullRequest(
    string MergeState,
    string Branch,
    string DependencyPrompt,
    string DependencyBranch,
    string NextPhase,
    string Json,
    string ReviewComments,
    string IssueComments,
    string Me,
    string PerCommentMax,
    int CommentsMax
)
{
    public static WorkPromptsPullRequest? Read(WorkRecords records)
    {
        string?[] texts =
        [
            records.Text("merge-state"),
            records.Text("branch"),
            records.Text("dependency-pr"),
            records.Text("dependency-branch"),
            records.Text("next-phase"),
            records.Text("pr-json"),
            records.Text("review-comments"),
            records.Text("issue-comments"),
            records.Text("me"),
            records.Text("comment-max"),
        ];

        return
            records.Number("comments-max") is { } commentsMax
            && texts
                is [
                    { } mergeState,
                    { } branch,
                    { } dependencyPrompt,
                    { } dependencyBranch,
                    { } nextPhase,
                    { } json,
                    { } reviewComments,
                    { } issueComments,
                    { } me,
                    { } perComment,
                ]
            ? new(
                MergeState: mergeState,
                Branch: branch,
                DependencyPrompt: dependencyPrompt,
                DependencyBranch: dependencyBranch,
                NextPhase: nextPhase,
                Json: json,
                ReviewComments: reviewComments,
                IssueComments: issueComments,
                Me: me,
                PerCommentMax: perComment,
                CommentsMax: commentsMax
            )
            : null;
    }
}
