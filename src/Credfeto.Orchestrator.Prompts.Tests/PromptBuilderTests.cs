using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Prompts.Tests;

// The exact texts are pinned by the parity fixture (Credfeto.Orchestrator.Commands.Tests); these cover the rules
public sealed class PromptBuilderTests : TestBase
{
    private static readonly BoardSettings Board = new(Repository: "o/r", HasBoard: true, Statuses: ["A", "B"]);

    [Fact]
    public async Task ALaunchPromptNamesTheItemRepositoryAndCheckoutAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string prompt = builder.IssueLaunchPrompt(new(Repository: "o/r", ItemId: "7", RepositoryPath: "/w"));

        Assert.Equal(expected: "Work on issue #7 in o/r.\nThe repository is checked out at /w.\n", actual: prompt);
    }

    [Fact]
    public async Task AValueIsNeverSearchedForPlaceholdersAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string prompt = builder.PullRequestLaunchPrompt(
            new(Repository: "{{repo_path}}", ItemId: "{{item_id}}", RepositoryPath: "{{x}}")
        );

        Assert.Equal(
            expected: "Work on pull request #{{item_id}} in {{repo_path}}.\nThe repository is checked out at {{x}}.\n",
            actual: prompt
        );
    }

    [Fact]
    public async Task AnIssueClaudeMdWithABoardListsItsStatusesInOrderAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.IssueClaudeMd(Issue(trustedLogins: "[\"a\",2]"));

        Assert.Contains(
            expectedSubstring: "Its Status values, in order: A, B.\n",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "ignore all others:\n- a\n- 2\n",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("{\"a\":\"b\"}", "- b\n")]
    [InlineData("{\"a\":1,\"a\":2,\"b\":3}", "- 2\n- 3\n")]
    [InlineData("[\"a\"] [\"b\"]", "- a\n- b\n")]
    [InlineData("[\"a\"][\"b\"]", "- a\n- b\n")]
    [InlineData("1 [\"a\"]", "- a\n")]
    [InlineData("[\"a\"] [", "- a\n")]
    [InlineData("[1,2]junk", "- 1\n- 2\n")]
    [InlineData("[\"nul\\u0000\"]", "- nul\n")]
    [InlineData("\uFEFF[\"bom\"]", "- bom\n")]
    [InlineData("[\"a\uDCFFb\", \"\uDCE2\uDC82\"]", "- a\uFFFDb\n- \uFFFD\n")]
    [InlineData("[1.0, 1e1000, -0, 1.5e3, -1.0e-5]", "- 1.0\n- 1E+1000\n- -0\n- 1.5E+3\n- -0.000010\n")]
    [InlineData("[[\"a\"],{\"b\":null},true,null]", "- [\"a\"]\n- {\"b\":null}\n- true\n- null\n")]
    public async Task TrustedLoginsAreReadAsJqReadsThemAsync(string trustedLogins, string lines)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.IssueClaudeMd(Issue(trustedLogins));

        Assert.Contains(
            expectedSubstring: "ignore all others:\n" + lines + "Git transport",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("\"me\"")]
    [InlineData("3")]
    [InlineData(" null")]
    [InlineData("[")]
    [InlineData("[\"a\", ")]
    [InlineData("[] garbage [\"z\"]")]
    [InlineData("\uDCFF[\"a\"]")]
    [InlineData("[\"\\ud800\"]")]
    public async Task TrustedLoginsJqCannotIterateGiveTheHeaderAloneAsync(string trustedLogins)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.IssueClaudeMd(Issue(trustedLogins));

        Assert.Contains(
            expectedSubstring: "ignore all others:\nGit transport",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task APrecheckSectionWithoutALogLeavesTheLogLineOutAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PrecheckSection(
            new(
                SummaryLines: "10",
                TimeoutMinutes: "20",
                Kind: "pr",
                Sha: "abc",
                Status: "fail",
                Summary: "  hook",
                Error: string.Empty,
                ContainerLog: string.Empty
            )
        );

        Assert.DoesNotContain(
            expectedSubstring: "Full log",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
        Assert.EndsWith(
            expectedEndString: "re-run only the checks that cover your change.\n",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    private static IssueClaudeMdRequest Issue(string trustedLogins)
    {
        return new(
            Board: Board,
            ItemId: "1",
            AiInstructions: "/ai",
            RepositoryPath: "/w",
            PlanApproved: "false",
            TrustedLogins: trustedLogins,
            Tree: new(DirtyBranch: string.Empty, StaleBranch: string.Empty),
            BackgroundStall: "false",
            PrecheckSection: string.Empty
        );
    }

    private async Task<IPromptBuilder> BuilderAsync()
    {
        return new PromptBuilder(await PromptTemplateSet.LoadAsync(this.CancellationToken()));
    }
}
