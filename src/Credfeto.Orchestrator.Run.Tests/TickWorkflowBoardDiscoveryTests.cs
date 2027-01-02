using System;
using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// discover_or_create_workflow_project in the tick (slice 128 of 128 of #252), through the cfwf MCP server (slice 139
// of 140): the disk cache and the run's memory before any GitHub call, a live discovery of the open Workflow project
// saved to the cache with the states named by themselves, a board made and its trusted users added as writers, and a
// creation or a projects read that fails, or more than one open Workflow project, disabling the board
public sealed class TickWorkflowBoardDiscoveryTests : TestBase
{
    [Fact]
    public async Task TheDiskCacheServesTheBoardWithoutAGitHubCallAsync()
    {
        FakeTickBoardTools tools = new();
        tools.Caches[TickBoards.RepoFull] = FakeTickBoardTools.CacheHit();
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "P1", actual: board.State.ProjectId);
        Assert.Equal(expected: "F1", actual: board.State.StatusFieldId);
        Assert.Equal(expected: "o3", actual: board.State.OptionIds["Development"]);
        Assert.Equal(expected: TickBoards.RepoFull, actual: board.State.CachedRepo);
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public async Task ARepositoryDiscoveredBeforeIsServedFromMemoryAsync()
    {
        FakeTickBoardTools tools = new();
        tools.Caches[TickBoards.RepoFull] = FakeTickBoardTools.CacheHit();
        tools.Caches["octo/gadgets"] = FakeTickBoardTools.CacheHit();
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());
        await board.DiscoverAsync(
            repository: TickBoards.Repository("gadgets"),
            cancellationToken: this.CancellationToken()
        );
        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 2, actual: tools.CacheLoads);
        Assert.Equal(expected: TickBoards.RepoFull, actual: board.State.CachedRepo);
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public async Task ALiveDiscoveryIsSavedToTheCacheAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("hasProjectsEnabled", TickBoards.Answer("true\n"));
        tools.OnGitHub(
            "board projects",
            TickBoards.Answer(
                TickBoards.Projects(("P0", "Workflow", true), ("P1", "Workflow", false), ("P2", "Other", false))
            )
        );
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Equal(
            expected:
            [
                "repo view octo/widgets --json hasProjectsEnabled --jq .hasProjectsEnabled",
                "board projects --repo octo/widgets",
            ],
            actual: tools.Calls
        );
        Assert.Equal(expected: "P1", actual: board.State.ProjectId);
        Assert.Equal(expected: "Status", actual: board.State.StatusFieldId);
        Assert.Equal(expected: TickBoards.States, actual: [.. board.State.OptionIds.Keys]);
        Assert.All(board.State.OptionIds, static option => Assert.Equal(expected: option.Key, actual: option.Value));
        string cache = tools.Files[TickBoards.SessionDirectory + "/project-cache.json"];
        Assert.Contains(expectedSubstring: "\"project_id\": \"P1\"", actualString: cache, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"cache_version\": \"2\"", actualString: cache, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DisabledProjectsAreEnabledBeforeTheReadAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("hasProjectsEnabled", TickBoards.Answer("false\n"));
        tools.OnGitHub("--enable-projects", TickBoards.Answer(string.Empty));
        tools.OnGitHub("board projects", TickBoards.Answer(TickBoards.Workflow()));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "repo edit octo/widgets --enable-projects", actual: tools.Calls[1]);
        Assert.Equal(expected: "P1", actual: board.State.ProjectId);
    }

    [Fact]
    public async Task ACreationThatFailsDisablesTheBoardAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("board projects", TickBoards.Answer(TickBoards.Projects(("P0", "Workflow", true))));
        tools.OnGitHub("board create", TickBoards.Failure("could not create the board\n"));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.True(condition: board.State.CreationFailed, userMessage: "the creation failed");
        Assert.Empty(board.State.ProjectId);
        Assert.Contains(
            "Workflow project: creating the board failed - could not create the board",
            tools.Warnings,
            StringComparer.Ordinal
        );
        Assert.Contains(
            "Workflow project: creation failed for octo/widgets - status updates disabled",
            tools.Warnings,
            StringComparer.Ordinal
        );
        Assert.False(tools.Files.ContainsKey(TickBoards.SessionDirectory + "/project-cache.json"), "nothing cached");
    }

    [Fact]
    public async Task AProjectsReadThatFailsCreatesNothingAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("board projects", TickBoards.Failure("Your token has not been granted the required scopes\n"));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Empty(board.State.ProjectId);
        Assert.False(board.State.CreationFailed, "no creation was tried");
        Assert.DoesNotContain(tools.Calls, static call => call.StartsWith("board create", StringComparison.Ordinal));
        Assert.Contains(tools.Warnings, static warning =>
            warning.StartsWith(
                "Workflow project: the projects read was refused for octo/widgets",
                StringComparison.Ordinal
            )
        );
    }

    [Theory]
    [InlineData(
        "[{\"closed\":false,\"id\":\"P1\",\"title\":\"Workflow\"},"
            + "{\"closed\":false,\"id\":\"P2\",\"title\":\"Workflow\"}]\n"
    )]
    [InlineData("{\"projects\":[]}\n")]
    [InlineData("not json\n")]
    public async Task TwoOpenBoardsOrAnUnreadableAnswerCreateNothingAsync(string answer)
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("board projects", TickBoards.Answer(answer));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Empty(board.State.ProjectId);
        Assert.False(board.State.CreationFailed, "no creation was tried");
        Assert.DoesNotContain(tools.Calls, static call => call.StartsWith("board create", StringComparison.Ordinal));
        Assert.NotEmpty(tools.Warnings);
    }

    [Fact]
    public async Task ACreatedBoardHasItsTrustedUsersAddedAsWritersAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("board projects", TickBoards.Answer("[]\n"));
        tools.OnGitHub("board create", TickBoards.Answer("{\"created\":true,\"id\":\"P9\",\"number\":9}\n"));
        tools.OnGitHub("board invite --repo octo/widgets --login alice", TickBoards.Failure("not a user\n"));
        tools.OnGitHub("board invite", TickBoards.Answer(string.Empty));
        tools.OnTool(
            words: "discovery trusted-logins",
            status: 0,
            output: "[\"github-advanced-security[bot]\",\"alice\",\"octo\"]\n"
        );
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "P9", actual: board.State.ProjectId);
        Assert.Equal(
            expected:
            [
                "repo view octo/widgets --json hasProjectsEnabled --jq .hasProjectsEnabled",
                "board projects --repo octo/widgets",
                "board create --repo octo/widgets",
                "board invite --repo octo/widgets --login alice",
                "board invite --repo octo/widgets --login octo",
            ],
            actual: tools.Calls
        );
        Assert.Contains(
            "Workflow project: adding alice to the board failed - not a user"
                + " - add collaborators manually at github.com",
            tools.Warnings,
            StringComparer.Ordinal
        );
        Assert.Contains("Workflow project ready for octo/widgets: P9", tools.Infos, StringComparer.Ordinal);
    }
}
