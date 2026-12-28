using System;
using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// discover_or_create_workflow_project in the tick (slice 128 of 128 of #252): the disk cache and the run's memory
// before any GitHub call, a live discovery saved to the cache, a creation or a projects read that fails disabling the
// board, and a conversion that failed recorded, alerted once and skipped until the marker expires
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
    public async Task ALiveDiscoveryOfAConvertedBoardIsSavedToTheCacheAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("hasProjectsEnabled", TickBoards.Answer("true\n"));
        tools.OnGitHub(
            "projectsV2",
            TickBoards.Answer(TickBoards.ProjectsPage(TickBoards.Project(TickBoards.StatusField())))
        );
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "P1", actual: board.State.ProjectId);
        Assert.Equal(expected: "F1", actual: board.State.StatusFieldId);
        Assert.Equal(expected: 10, actual: board.State.OptionIds.Count);
        Assert.Equal(expected: "o9", actual: board.State.OptionIds["Complete"]);
        string cache = tools.Files[TickBoards.SessionDirectory + "/project-cache.json"];
        Assert.Contains(expectedSubstring: "\"project_id\": \"P1\"", actualString: cache, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"cache_version\": \"2\"", actualString: cache, StringComparison.Ordinal);
        Assert.DoesNotContain(tools.Calls, static call => call.Contains("createProjectV2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DisabledProjectsAreEnabledBeforeTheReadAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("hasProjectsEnabled", TickBoards.Answer("false\n"));
        tools.OnGitHub("--enable-projects", TickBoards.Answer(string.Empty));
        tools.OnGitHub(
            "projectsV2",
            TickBoards.Answer(TickBoards.ProjectsPage(TickBoards.Project(TickBoards.StatusField())))
        );
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "repo edit octo/widgets --enable-projects", actual: tools.Calls[1]);
        Assert.Equal(expected: "P1", actual: board.State.ProjectId);
    }

    [Fact]
    public async Task ACreationThatFailsDisablesTheBoardAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("projectsV2", TickBoards.Answer(TickBoards.ProjectsPage()));
        tools.OnGitHub("organization(login", TickBoards.Failure("Could not resolve to an Organization\n"));
        tools.OnGitHub("user(login", TickBoards.Failure("Could not resolve to a User\n"));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.True(condition: board.State.CreationFailed, userMessage: "the creation failed");
        Assert.Empty(board.State.ProjectId);
        Assert.Contains(tools.Warnings, static warning =>
            warning.StartsWith("Workflow project: cannot resolve owner node ID", StringComparison.Ordinal)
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
        tools.OnGitHub("projectsV2", TickBoards.Failure("Your token has not been granted the required scopes\n"));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Empty(board.State.ProjectId);
        Assert.False(board.State.CreationFailed, "no creation was tried");
        Assert.DoesNotContain(tools.Calls, static call => call.Contains("createProjectV2", StringComparison.Ordinal));
        Assert.Contains(tools.Warnings, static warning =>
            warning.Contains("GraphQL auth failed", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ACreatedProjectIsConvertedAndItsUsersInvitedAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub("projectsV2", TickBoards.Answer(TickBoards.ProjectsPage()));
        tools.OnGitHub("organization(login", TickBoards.Answer("ORG1\n"));
        tools.OnGitHub("repository(owner:$o,name:$r){id}", TickBoards.Answer("R1\n"));
        tools.OnGitHub("createProjectV2", TickBoards.Answer("P1\n"));
        tools.OnGitHub("u0:user", TickBoards.Answer("{\"data\":{\"u0\":{\"id\":\"U0\"}}}"));
        tools.OnTool(
            words: "discovery trusted-logins",
            status: 0,
            output: "[\"github-advanced-security[bot]\",\"octo\"]\n"
        );
        tools.OnGitHub(
            "--input -",
            TickBoards.Answer("{}"),
            TickBoards.Answer(
                "{\"data\":{\"node\":{\"fields\":{\"nodes\":["
                    + TickBoards.StatusField()
                    + "]},\"workflows\":{\"nodes\":[]}}}}"
            )
        );
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "P1", actual: board.State.ProjectId);
        Assert.Equal(expected: "F1", actual: board.State.StatusFieldId);
        string lookup = tools.Calls.Single(static call => call.Contains("u0:user", StringComparison.Ordinal));
        Assert.Contains(expectedSubstring: "login:\"octo\"", actualString: lookup, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: "[bot]", actualString: lookup, StringComparison.Ordinal);
        Assert.Contains(tools.Inputs, static input => input?.Contains("\"WRITER\"", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task AConversionThatFailedRecentlyIsSkippedWithoutACallAsync()
    {
        FakeTickBoardTools tools = new();
        tools.Files[TickBoards.SessionDirectory + "/board-conversion-failed"] = "1799999990\n";
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.True(condition: board.State.ConversionFailed, userMessage: "the conversion failed recently");
        Assert.Empty(board.State.ProjectId);
        Assert.Empty(tools.Calls);
        Assert.Equal(expected: 0, actual: tools.CacheLoads);
    }

    [Fact]
    public async Task AnExpiredConversionFailureIsTriedAgainAsync()
    {
        FakeTickBoardTools tools = new();
        tools.Files[TickBoards.SessionDirectory + "/board-conversion-failed"] = "1799990000\n";
        tools.OnGitHub(
            "projectsV2",
            TickBoards.Answer(TickBoards.ProjectsPage(TickBoards.Project(TickBoards.StatusField())))
        );
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings());

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.False(board.State.ConversionFailed, "the marker has expired");
        Assert.Equal(expected: "P1", actual: board.State.ProjectId);
    }

    [Fact]
    public async Task AFailedConversionIsRecordedAlertedAndSkippedForTheRunAsync()
    {
        FakeTickBoardTools tools = new();
        tools.OnGitHub(
            "projectsV2",
            TickBoards.Answer(
                TickBoards.ProjectsPage(TickBoards.Project(TickBoards.StatusField(), TickBoards.LegacyField()))
            )
        );
        tools.OnGitHub("--input -", TickBoards.Failure("HTTP 502\n"));
        TickWorkflowBoard board = new(tools: tools, settings: TickBoards.Settings("https://hooks.invalid/a"));

        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());
        int calls = tools.Calls.Count;
        await board.DiscoverAsync(repository: TickBoards.Repository(), cancellationToken: this.CancellationToken());

        Assert.True(condition: board.State.ConversionFailed, userMessage: "the conversion failed");
        Assert.Empty(board.State.ProjectId);
        Assert.Equal(expected: calls, actual: tools.Calls.Count);
        Assert.Equal(
            expected: "1800000000\n",
            actual: tools.Files[TickBoards.SessionDirectory + "/board-conversion-failed"]
        );
        (string url, string payload) = Assert.Single(tools.Posts);
        Assert.Equal(expected: "https://hooks.invalid/a", actual: url);
        Assert.Contains(
            expectedSubstring: "reading the board's items",
            actualString: payload,
            StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "Workflow Board Conversion Failed: octo/widgets",
            actualString: payload,
            StringComparison.Ordinal
        );
        Assert.True(
            condition: tools.Files.ContainsKey(
                TickBoards.StateDirectory + "/.board_conversion_failed_octo_widgets.state"
            ),
            userMessage: "the notice's time is recorded"
        );
    }
}
