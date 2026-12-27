using System.Threading.Tasks;
using Credfeto.Orchestrator.Prompts;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The self-heal Blocked reason tells a human how to sign off a plan in the words the session prompt uses: the
// PlanApprovalInstruction templates, so the two can never drift apart
public sealed class IssuePathInstructionTests : TestBase
{
    [Theory]
    [InlineData("PlanApprovalInstructionBoard", IssuePath.PlanApprovalBoardInstruction)]
    [InlineData("PlanApprovalInstructionComment", IssuePath.PlanApprovalCommentInstruction)]
    public async Task TheSelfHealInstructionIsTheSessionPromptsTemplateAsync(string template, string instruction)
    {
        PromptTemplateSet templates = await PromptTemplateSet.LoadAsync(this.CancellationToken());

        Assert.Equal(expected: templates.Text(template).TrimEnd('\n'), actual: instruction);
    }
}
