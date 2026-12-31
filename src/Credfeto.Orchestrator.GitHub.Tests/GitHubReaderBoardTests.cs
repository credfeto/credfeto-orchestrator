using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// The Workflow board reads: every card with its Status, and one item's card
public sealed class GitHubReaderBoardTests : TestBase
{
    [Fact]
    public async Task TheBoardItemsAreAskedOfWorkflowBoardItemsWithoutTheUnsetCardsAsync()
    {
        FakeMcpToolCaller tools = new(
            result: """
            {"repository":"org/repo","total":3,"items":[
              {"kind":"Issue","repository":"org/repo","number":7,"state":"Approved"},
              {"kind":"PullRequest","repository":"org/other","number":12,"state":"AI Review"},
              {"kind":"Issue","repository":"org/repo","number":9,"state":null}
            ]}
            """,
            error: null
        );

        IReadOnlyList<BoardItem> items = await new GitHubReader(tools).BoardItemsAsync(
            repository: "org/repo",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected:
            [
                new BoardItem(PullRequest: false, Repository: "org/repo", Number: 7, State: "Approved"),
                new BoardItem(PullRequest: true, Repository: "org/other", Number: 12, State: "AI Review"),
            ],
            actual: items
        );
        Assert.Equal(expected: "workflow_board_items", actual: tools.Tool);
        Assert.Equal(
            expected: new Dictionary<string, string>(StringComparer.Ordinal) { ["repo"] = "org/repo" },
            actual: tools.Arguments
        );
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"items":[null]}""")]
    [InlineData("""{"items":[{"kind":"Draft","repository":"org/repo","number":7,"state":"Approved"}]}""")]
    [InlineData("""{"items":[{"kind":"Issue","repository":"","number":7,"state":"Approved"}]}""")]
    [InlineData("""{"items":[{"kind":"Issue","repository":"org/repo","number":0,"state":"Approved"}]}""")]
    public async Task BoardItemsInAnotherShapeAreAFailedReadAsync(string result)
    {
        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            new GitHubReader(new FakeMcpToolCaller(result: result, error: null))
                .BoardItemsAsync(repository: "org/repo", cancellationToken: this.CancellationToken())
                .AsTask()
        );

        Assert.Equal(
            expected: "the cfwf MCP server's workflow_board_items result is not in the expected shape",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData(true, "pr", """{"outcome":"Found","state":"AI Review"}""", true, "AI Review")]
    [InlineData(false, "issue", """{"outcome":"Found","state":"Approved"}""", true, "Approved")]
    [InlineData(false, "issue", """{"outcome":"Unset","state":null}""", true, "")]
    [InlineData(true, "pr", """{"outcome":"NotOnBoard","state":null}""", false, "")]
    public async Task AnItemsCardIsAskedOfWorkflowStatusCheckAsync(
        bool pullRequest,
        string option,
        string result,
        bool onBoard,
        string state
    )
    {
        FakeMcpToolCaller tools = new(result: result, error: null);

        BoardItemStatus status = await new GitHubReader(tools).BoardItemStatusAsync(
            repository: "org/repo",
            pullRequest: pullRequest,
            number: 7,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: new BoardItemStatus(OnBoard: onBoard, State: state), actual: status);
        Assert.Equal(expected: "workflow_status_check", actual: tools.Tool);
        Assert.Equal(
            expected: new Dictionary<string, string>(StringComparer.Ordinal) { ["repo"] = "org/repo", [option] = "7" },
            actual: tools.Arguments
        );
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"outcome":"Found","state":""}""")]
    [InlineData("""{"outcome":"Ambiguous"}""")]
    public async Task AnItemsCardInAnotherShapeIsAFailedReadAsync(string result)
    {
        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            new GitHubReader(new FakeMcpToolCaller(result: result, error: null))
                .BoardItemStatusAsync(
                    repository: "org/repo",
                    pullRequest: false,
                    number: 7,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "the cfwf MCP server's workflow_status_check result is not in the expected shape",
            actual: exception.Message
        );
    }
}
