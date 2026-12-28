using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What oneshot sends run work-start (slice 127 of 128 of #252): the item's context, the .ai-instructions file found,
// the PR and Issue lifetime caps, and the rules clone with where the agent's container sees it and the checkout
[DebuggerDisplay("{Context.Named}")]
public sealed record WorkStartRequest(
    WorkContext Context,
    string Instructions,
    int MaxPullRequestTotal,
    int MaxIssueTotal,
    string RulesDirectory,
    string ContainerRepository,
    string ContainerRules
)
{
    public static WorkStartRequest? Read(WorkRecords records)
    {
        WorkContext? context = WorkContext.Read(records);
        int?[] numbers = [records.Number("max-pr-total"), records.Number("max-issue-total")];
        string?[] texts =
        [
            records.Text("ai-instructions"),
            records.Text("rules"),
            records.Text("container-repo"),
            records.Text("container-rules"),
        ];

        return
            context is not null
            && numbers is [{ } maxPullRequest, { } maxIssue]
            && texts is [{ } instructions, { } rules, { } containerRepository, { } containerRules]
            ? new(
                Context: context,
                Instructions: instructions,
                MaxPullRequestTotal: maxPullRequest,
                MaxIssueTotal: maxIssue,
                RulesDirectory: rules,
                ContainerRepository: containerRepository,
                ContainerRules: containerRules
            )
            : null;
    }
}
