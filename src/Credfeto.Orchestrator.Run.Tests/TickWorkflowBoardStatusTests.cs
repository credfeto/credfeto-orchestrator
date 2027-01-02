using System;
using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The board's writes and reads in the tick (slice 128 of 128 of #252): the missing-board report once per repository,
// status writes with and without a board, the plan-approval listing read once per repository, the card read on a
// listing miss, and the PR's sync from its linked issues: forward only, never below Development, Not Started on first
// touch of a PR that closes no issue, and nothing written over a card that could not be read; an Issue set to Not
// Started only when the board holds no status for it, never over one, and never when its card could not be read
public sealed class TickWorkflowBoardStatusTests : TestBase
{
    private const string ADD = "addProjectV2ItemById";

    private const string SET = "updateProjectV2ItemFieldValue";

    [Fact]
    public async Task TheMissingBoardIsReportedOncePerRepositoryAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("issue list", TickBoards.Answer("[]"));
        tools.OnGitHub("issue create", TickBoards.Answer("https://github.invalid/octo/widgets/issues/1\n"));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.ReportMissingAsync(
            repository: TickBoards.Repository(),
            cancellationToken: this.CancellationToken()
        );
        await board.ReportMissingAsync(
            repository: TickBoards.Repository(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 2, actual: tools.Calls.Count);
        string created = tools.Calls[1];
        Assert.StartsWith(
            expectedStartString: "issue create --repo octo/widgets --title Set up the Workflow project --label AI-Work",
            actualString: created,
            StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "the first time an item of octo/widgets is added to the board",
            actualString: created,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnOpenSetupIssueIsLeftAloneAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("issue list", TickBoards.Answer("[{\"number\":4,\"title\":\"Set up the Workflow project\"}]"));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.ReportMissingAsync(
            repository: TickBoards.Repository(),
            cancellationToken: this.CancellationToken()
        );
        await board.ReportMissingAsync(
            repository: TickBoards.Repository(),
            cancellationToken: this.CancellationToken()
        );

        string listed = Assert.Single(tools.Calls);
        Assert.StartsWith(expectedStartString: "issue list", actualString: listed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailedIssueListFilesNothingAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("issue list", TickBoards.Failure("HTTP 502\n"));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.ReportMissingAsync(
            repository: TickBoards.Repository(),
            cancellationToken: this.CancellationToken()
        );

        Assert.DoesNotContain(tools.Calls, static call => call.StartsWith("issue create", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStatusUpdateWithoutABoardMakesNoCallAsync()
    {
        FakeTickBoardTools tools = new();
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.UpdateStatusAsync(
            repository: TickBoards.Repository(),
            itemType: "Issue",
            number: "7",
            statusName: "Planning",
            cancellationToken: this.CancellationToken()
        );

        Assert.Empty(tools.Calls);
    }

    [Fact]
    public async Task AStatusUpdateAddsTheItemAndSetsItsStatusAsync()
    {
        FakeTickBoardTools tools = BoardTools();
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await board.UpdateStatusAsync(
            repository: TickBoards.Repository(),
            itemType: "Issue",
            number: "7",
            statusName: "Planning",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: "api repos/octo/widgets/issues/7", actual: tools.Calls[0]);
        Assert.EndsWith(expectedEndString: "-f p=P1 -f c=N7", actualString: tools.Calls[1], StringComparison.Ordinal);
        Assert.EndsWith(
            expectedEndString: "-f p=P1 -f i=I7 -f f=F1 -f v=o1",
            actualString: tools.Calls[2],
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnUnknownStatusIsNotWrittenAsync()
    {
        FakeTickBoardTools tools = BoardTools();
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await board.UpdateStatusAsync(
            repository: TickBoards.Repository(),
            itemType: "Issue",
            number: "7",
            statusName: "Shipped",
            cancellationToken: this.CancellationToken()
        );

        Assert.Empty(tools.Calls);
        Assert.Contains(
            "Workflow: unknown status 'Shipped' - skipping update for Issue #7",
            tools.Warnings,
            StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AFailedAddDropsTheCachedBoardAsync()
    {
        FakeTickBoardTools tools = new();
        tools.Caches[TickBoards.RepoFull] = FakeTickBoardTools.CacheHit();
        tools.Files[TickBoards.SessionDirectory + "/project-cache.json"] = "{}";
        tools.OnGitHub("api repos/", TickBoards.Answer("{\"node_id\":\"N7\"}"));
        tools.OnGitHub(ADD, TickBoards.Failure("Could not resolve to a node\n"));
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await board.UpdateStatusAsync(
            repository: TickBoards.Repository(),
            itemType: "PullRequest",
            number: "7",
            statusName: "Planning",
            cancellationToken: this.CancellationToken()
        );

        Assert.Empty(board.State.ProjectId);
        Assert.Empty(board.State.CachedRepo);
        Assert.False(tools.Files.ContainsKey(TickBoards.SessionDirectory + "/project-cache.json"), "cache removed");
        Assert.DoesNotContain(tools.Calls, static call => call.Contains(SET, StringComparison.Ordinal));
        Assert.Contains(
            "Workflow: failed to add PullRequest #7 to project - Could not resolve to a node - skipping board update",
            tools.Warnings,
            StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ThePlanApprovalListingIsReadOncePerRepositoryAsync()
    {
        FakeTickBoardTools tools = new();
        tools.Caches[TickBoards.RepoFull] = FakeTickBoardTools.CacheHit();
        tools.OnTool(
            words: "github board-items",
            status: 0,
            output: TickBoards.Items((false, 7, "o2"), (false, 8, "o1"))
        );
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        bool seven = await board.PlanApprovedAsync(
            repository: TickBoards.Repository(),
            itemRepo: TickBoards.RepoFull,
            itemId: "7",
            cancellationToken: this.CancellationToken()
        );
        bool eight = await board.PlanApprovedAsync(
            repository: TickBoards.Repository(),
            itemRepo: TickBoards.RepoFull,
            itemId: "8",
            cancellationToken: this.CancellationToken()
        );

        Assert.True(condition: seven, userMessage: "7 is Approved");
        Assert.False(condition: eight, userMessage: "8 is Planning");
        Assert.Equal(expected: "github board-items --repo octo/widgets", actual: Assert.Single(tools.ToolCalls));
    }

    [Fact]
    public async Task AnApprovedPullRequestIsNoPlanApprovalAsync()
    {
        FakeTickBoardTools tools = new();
        tools.Caches[TickBoards.RepoFull] = FakeTickBoardTools.CacheHit();
        tools.OnTool(words: "github board-items", status: 0, output: TickBoards.Items((true, 7, "o2")));
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        bool approved = await board.PlanApprovedAsync(
            repository: TickBoards.Repository(),
            itemRepo: TickBoards.RepoFull,
            itemId: "7",
            cancellationToken: this.CancellationToken()
        );

        Assert.False(condition: approved, userMessage: "only an issue carries a plan");
    }

    [Theory]
    [InlineData(1, "", "fetch_board_approved_items: board read failed for octo/widgets")]
    [InlineData(
        0,
        "Issue octo/widgets/7\n",
        "fetch_board_approved_items: the board read for octo/widgets printed an answer that cannot be read"
    )]
    public async Task AFailedBoardListingApprovesNothingAndWarnsAsync(int status, string output, string warning)
    {
        FakeTickBoardTools tools = new();
        tools.Caches[TickBoards.RepoFull] = FakeTickBoardTools.CacheHit();
        tools.OnTool(words: "github board-items", status: status, output: output);
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        bool approved = await board.PlanApprovedAsync(
            repository: TickBoards.Repository(),
            itemRepo: TickBoards.RepoFull,
            itemId: "7",
            cancellationToken: this.CancellationToken()
        );

        Assert.False(condition: approved, userMessage: "the listing was not read");
        Assert.Contains(expected: warning, collection: tools.Warnings, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task WithoutABoardNoPlanIsApprovedAsync()
    {
        FakeTickBoardTools tools = new();
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());
        tools.OnGitHub("projectsV2", TickBoards.Failure("HTTP 502\n"));

        bool approved = await board.PlanApprovedAsync(
            repository: TickBoards.Repository(),
            itemRepo: TickBoards.RepoFull,
            itemId: "7",
            cancellationToken: this.CancellationToken()
        );

        Assert.False(condition: approved, userMessage: "there is no board");
        Assert.Empty(tools.Calls);
        Assert.Empty(tools.ToolCalls);
    }

    [Fact]
    public async Task ABoardThatCannotBeFoundIsNotQueriedAgainForThePlanApprovalAsync()
    {
        FakeTickBoardTools tools = new();
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());
        tools.OnGitHub("projectsV2", TickBoards.Failure("HTTP 502\n"));

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());
        int discovered = tools.Calls.Count;
        bool approved = await board.PlanApprovedAsync(
            repository: TickBoards.Repository(),
            itemRepo: TickBoards.RepoFull,
            itemId: "7",
            cancellationToken: this.CancellationToken()
        );

        Assert.False(condition: approved, userMessage: "there is no board");
        Assert.Equal(expected: discovered, actual: tools.Calls.Count);
        Assert.Empty(tools.ToolCalls);
    }

    [Fact]
    public async Task WithoutABoardTheSubstatusIsUnknownAsync()
    {
        FakeTickBoardTools tools = new();
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());
        tools.OnGitHub("projectsV2", TickBoards.Failure("HTTP 502\n"));

        string substatus = await board.SubstatusAsync(
            repository: TickBoards.Repository(),
            itemType: "Issue",
            itemId: "7",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: "Unknown", actual: substatus);
    }

    [Fact]
    public async Task AListingMissReadsTheItemsOwnCardAsync()
    {
        FakeTickBoardTools tools = new();
        tools.Caches[TickBoards.RepoFull] = FakeTickBoardTools.CacheHit();
        tools.OnTool(words: "github board-item-status", status: 0, output: TickBoards.Card("o4"));
        tools.OnTool(words: "github board-items", status: 0, output: TickBoards.Items((false, 8, "o1")));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        string seven = await board.SubstatusAsync(
            repository: TickBoards.Repository(),
            itemType: "Issue",
            itemId: "7",
            cancellationToken: this.CancellationToken()
        );
        string eight = await board.SubstatusAsync(
            repository: TickBoards.Repository(),
            itemType: "Issue",
            itemId: "8",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: "AI Simplify", actual: seven);
        Assert.Equal(expected: "Planning", actual: eight);
        Assert.Equal(
            expected:
            [
                "github board-items --repo octo/widgets",
                "github board-item-status --repo octo/widgets --issue 7",
            ],
            actual: tools.ToolCalls
        );
        Assert.Equal(expected: "present", actual: board.State.ItemBoardPresence["octo/widgets/7"]);
        Assert.Equal(expected: "1", actual: board.State.ItemStatusFetched[TickBoards.RepoFull]);
    }

    [Theory]
    [InlineData("o5", "o8", null)]
    [InlineData("o1", "o0", "o3")]
    [InlineData("o7", "o3", "o7")]
    [InlineData("o3", "o3", null)]
    public async Task ThePullRequestFollowsItsIssueForwardOnlyAndNeverBelowDevelopmentAsync(
        string issueOption,
        string pullRequestOption,
        string? written
    )
    {
        FakeTickBoardTools tools = BoardTools();
        tools.OnTool(words: "github pr-closing-issues", status: 0, output: "7\n");
        tools.OnTool(
            words: "github board-items",
            status: 0,
            output: TickBoards.Items((false, 7, issueOption), (true, 12, pullRequestOption))
        );
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await board.SyncPullRequestFromLinkedIssuesAsync(
            repository: TickBoards.Repository(),
            pullRequest: "12",
            firstTouch: false,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: "github pr-closing-issues --repo octo/widgets --pr 12", actual: tools.ToolCalls[0]);
        AssertWritten(tools: tools, option: written);
    }

    [Theory]
    [InlineData(true, "o0")]
    [InlineData(false, null)]
    public async Task APullRequestClosingNoIssueIsNotStartedOnlyOnFirstTouchAsync(bool firstTouch, string? written)
    {
        FakeTickBoardTools tools = BoardTools();
        tools.OnTool(words: "github pr-closing-issues", status: 0, output: string.Empty);
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await board.SyncPullRequestFromLinkedIssuesAsync(
            repository: TickBoards.Repository(),
            pullRequest: "12",
            firstTouch: firstTouch,
            cancellationToken: this.CancellationToken()
        );

        AssertWritten(tools: tools, option: written);
    }

    [Fact]
    public async Task AnUnreadableClosingIssueListLeavesTheBoardAloneAsync()
    {
        FakeTickBoardTools tools = BoardTools();
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await board.SyncPullRequestFromLinkedIssuesAsync(
            repository: TickBoards.Repository(),
            pullRequest: "12",
            firstTouch: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Empty(tools.Calls);
        Assert.Contains(tools.Warnings, static warning =>
            warning.StartsWith("Could not read the issues PR #12", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "o3")]
    public async Task AnUnrankedPullRequestIsRaisedOnlyWhenItsCardWasReadAsync(bool cardRead, string? written)
    {
        FakeTickBoardTools tools = BoardTools();
        tools.OnTool(words: "github pr-closing-issues", status: 0, output: "7\n");
        tools.OnTool(words: "github board-items", status: 0, output: TickBoards.Items((false, 7, "o1")));
        tools.OnTool(
            words: "github board-item-status",
            status: cardRead ? 0 : 1,
            output: cardRead ? TickBoards.Card(null) : string.Empty
        );
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await board.SyncPullRequestFromLinkedIssuesAsync(
            repository: TickBoards.Repository(),
            pullRequest: "12",
            firstTouch: true,
            cancellationToken: this.CancellationToken()
        );

        AssertWritten(tools: tools, option: written);
        Assert.Equal(
            expected: cardRead ? "absent" : "unknown",
            actual: board.State.ItemBoardPresence["octo/widgets/12"]
        );
    }

    [Fact]
    public async Task AnIssueWithNoCardIsStartedAsync()
    {
        FakeTickBoardTools tools = BoardTools();
        tools.OnTool(words: "github board-items", status: 0, output: string.Empty);
        tools.OnTool(words: "github board-item-status", status: 0, output: TickBoards.Card(null));
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await this.StartIssueAsync(board);

        AssertWritten(tools: tools, option: "o0", item: "I7");
        Assert.Equal(
            expected:
            [
                "github board-items --repo octo/widgets",
                "github board-item-status --repo octo/widgets --issue 7",
            ],
            actual: tools.ToolCalls
        );
    }

    [Fact]
    public async Task AnIssueWhoseCardHasNoStatusIsStartedAsync()
    {
        FakeTickBoardTools tools = BoardTools();
        tools.OnTool(words: "github board-items", status: 0, output: string.Empty);
        tools.OnTool(words: "github board-item-status", status: 0, output: "present\t\n");
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await this.StartIssueAsync(board);

        AssertWritten(tools: tools, option: "o0", item: "I7");
    }

    [Theory]
    [InlineData("o0")]
    [InlineData("o1")]
    [InlineData("o2")]
    [InlineData("o3")]
    [InlineData("o8")]
    public async Task AnIssueTheListingHoldsAtAStatusIsLeftAloneAsync(string option)
    {
        FakeTickBoardTools tools = BoardTools();
        tools.OnTool(words: "github board-items", status: 0, output: TickBoards.Items((false, 7, option)));
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await this.StartIssueAsync(board);

        AssertWritten(tools: tools, option: null, item: "I7");
        Assert.Empty(tools.Calls);
        Assert.Equal(expected: ["github board-items --repo octo/widgets"], actual: tools.ToolCalls);
    }

    [Theory]
    [InlineData("o1")]
    [InlineData("o2")]
    [InlineData("o3")]
    public async Task AnIssueWhoseOwnCardHoldsAStatusIsLeftAloneAsync(string option)
    {
        FakeTickBoardTools tools = BoardTools();
        tools.OnTool(words: "github board-items", status: 1, output: string.Empty);
        tools.OnTool(words: "github board-item-status", status: 0, output: TickBoards.Card(option));
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await this.StartIssueAsync(board);

        AssertWritten(tools: tools, option: null, item: "I7");
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public async Task AnIssueAtAStatusTheBoardsOptionsDoNotNameIsLeftAloneAsync()
    {
        FakeTickBoardTools tools = BoardTools();
        tools.OnTool(words: "github board-items", status: 0, output: string.Empty);
        tools.OnTool(words: "github board-item-status", status: 0, output: "present\tShipped\n");
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await this.StartIssueAsync(board);

        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData(1, "")]
    [InlineData(0, "maybe\n")]
    public async Task AnIssueWhoseCardCannotBeReadIsNotWrittenAsync(int status, string output)
    {
        FakeTickBoardTools tools = BoardTools();
        tools.OnTool(words: "github board-items", status: 1, output: string.Empty);
        tools.OnTool(words: "github board-item-status", status: status, output: output);
        TickWorkflowBoard board = await this.DiscoveredAsync(tools);

        await this.StartIssueAsync(board);

        Assert.Empty(tools.Calls);
        Assert.Contains(
            "Workflow: could not read Issue #7's card - leaving its board status unchanged this tick",
            tools.Infos,
            StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AnIssueIsNotStartedWithoutABoardAsync()
    {
        FakeTickBoardTools tools = new();
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await this.StartIssueAsync(board);

        Assert.Empty(tools.Calls);
        Assert.Empty(tools.ToolCalls);
    }

    private ValueTask StartIssueAsync(TickWorkflowBoard board)
    {
        return board.StartIssueIfUnsetAsync(
            repository: TickBoards.Repository(),
            number: "7",
            cancellationToken: this.CancellationToken()
        );
    }

    // The board P1 from the cache, with the item reads and writes answered
    private static FakeTickBoardTools BoardTools()
    {
        FakeTickBoardTools tools = new();
        tools.Caches[TickBoards.RepoFull] = FakeTickBoardTools.CacheHit();
        tools.OnGitHub("api repos/octo/widgets/issues/7", TickBoards.Answer("{\"node_id\":\"N7\"}"));
        tools.OnGitHub("api repos/octo/widgets/pulls/12", TickBoards.Answer("{\"node_id\":\"N12\"}"));
        tools.OnGitHub("c=N7", TickBoards.Answer("{\"data\":{\"addProjectV2ItemById\":{\"item\":{\"id\":\"I7\"}}}}"));
        tools.OnGitHub("c=N12", TickBoards.Answer("{\"data\":{\"addProjectV2ItemById\":{\"item\":{\"id\":\"I12\"}}}}"));
        tools.OnGitHub(SET, TickBoards.Answer("{}"));

        return tools;
    }

    private async ValueTask<TickWorkflowBoard> DiscoveredAsync(FakeTickBoardTools tools)
    {
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());
        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());
        Assert.Equal(expected: "P1", actual: board.State.ProjectId);

        return board;
    }

    // The item's Status write with the option (the PR's unless another item is named), or no write at all for null
    private static void AssertWritten(FakeTickBoardTools tools, string? option, string item = "I12")
    {
        string[] writes = [.. tools.Calls.Where(static call => call.Contains(SET, StringComparison.Ordinal))];

        if (option is null)
        {
            Assert.Empty(writes);

            return;
        }

        string write = Assert.Single(writes);
        Assert.EndsWith(
            expectedEndString: "-f i=" + item + " -f f=F1 -f v=" + option,
            actualString: write,
            StringComparison.Ordinal
        );
    }
}
