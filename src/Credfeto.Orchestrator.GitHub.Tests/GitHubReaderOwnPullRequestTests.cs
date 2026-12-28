using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// The pivot's read (#1745): the newest open pull request the bot owns, by its author and assignees
public sealed class GitHubReaderOwnPullRequestTests : TestBase
{
    private const string MIXED = """
        {"repository":"org/repo","pullRequests":[
          {"number":3,"author":"Bot-User","labels":[]},
          {"number":8,"author":"someone","labels":[]},
          {"number":12,"author":"app/prpixie","labels":["auto-pr","BLOCKED"]},
          {"number":20,"author":"app/PRPIXIE","labels":["auto-pr"]},
          {"number":31,"author":"app/dependabot","labels":["dependencies"]}
        ]}
        """;

    private const string UNASSIGNED_BOT = """{"author":"bot-user","assignees":""}""";

    private const string UNASSIGNED_HUMAN = """{"author":"someone","assignees":""}""";

    private const string HUMAN_ASSIGNED = """{"author":"app/prpixie","assignees":"alice"}""";

    private const string BOT_ASSIGNED = """{"author":"someone","assignees":"alice, BOT-USER"}""";

    [Fact]
    public async Task TheNewestPullRequestTheBotOwnsIsTheAnswerAsync()
    {
        FakeMcpToolCaller tools = new(
            result: MIXED,
            error: null,
            views: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["20"] = HUMAN_ASSIGNED,
                ["8"] = BOT_ASSIGNED,
                ["3"] = UNASSIGNED_BOT,
            }
        );

        int? number = await ReadAsync(tools: tools, includeBlocked: false, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 8, actual: number);
        Assert.Equal(expected: "20|8", actual: string.Join(separator: '|', values: tools.Viewed));
        Assert.Equal(expected: "pr_view", actual: tools.Tool);
        Assert.Equal(
            expected: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repo"] = "org/repo",
                ["pr"] = "8",
                ["fields"] = "[\"author\",\"assignees\"]",
            },
            actual: tools.Arguments
        );
    }

    [Fact]
    public async Task BlockedPullRequestsAreKeptWhenAskedForAsync()
    {
        FakeMcpToolCaller tools = new(
            result: MIXED,
            error: null,
            views: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["20"] = HUMAN_ASSIGNED,
                ["12"] = """{"author":"app/prpixie","assignees":""}""",
            }
        );

        int? number = await ReadAsync(tools: tools, includeBlocked: true, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 12, actual: number);
    }

    [Fact]
    public async Task AnUnassignedPullRequestSomeoneElseOpenedIsNotTheBotsAsync()
    {
        FakeMcpToolCaller tools = new(
            result: MIXED,
            error: null,
            views: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["20"] = HUMAN_ASSIGNED,
                ["8"] = UNASSIGNED_HUMAN,
                ["3"] = HUMAN_ASSIGNED,
            }
        );

        int? number = await ReadAsync(tools: tools, includeBlocked: false, cancellationToken: this.CancellationToken());

        Assert.Null(number);
        Assert.Equal(expected: "20|8|3", actual: string.Join(separator: '|', values: tools.Viewed));
    }

    [Fact]
    public async Task APullRequestWhoseOwnerCannotBeReadIsPassedOverAsync()
    {
        FakeMcpToolCaller tools = new(
            result: MIXED,
            error: null,
            views: new Dictionary<string, string>(StringComparer.Ordinal) { ["3"] = UNASSIGNED_BOT }
        );

        int? number = await ReadAsync(tools: tools, includeBlocked: false, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 3, actual: number);
    }

    [Fact]
    public async Task NoPullRequestOfTheBotsAfterAFailedViewIsAFailedReadAsync()
    {
        FakeMcpToolCaller tools = new(
            result: MIXED,
            error: null,
            views: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["20"] = HUMAN_ASSIGNED,
                ["3"] = """{"author":"bot-user"}""",
            }
        );

        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            ReadAsync(tools: tools, includeBlocked: false, cancellationToken: this.CancellationToken())
        );

        Assert.Equal(
            expected: "the cfwf MCP server's pr_view result is not in the expected shape",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData("""{"repository":"org/repo"}""")]
    [InlineData("""{"pullRequests":[null]}""")]
    [InlineData("""{"pullRequests":[{"number":4,"labels":[]}]}""")]
    [InlineData("""{"pullRequests":[{"number":4,"author":"someone"}]}""")]
    [InlineData("""{"pullRequests":[{"number":4,"author":"someone","labels":[null]}]}""")]
    [InlineData("""{"pullRequests":[{"number":0,"author":"bot-user","labels":[]}]}""")]
    public async Task AListInAnotherShapeIsAFailedReadEvenWhenNoEntryWouldBeKeptAsync(string result)
    {
        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            ReadAsync(
                tools: new(result: result, error: null),
                includeBlocked: false,
                cancellationToken: this.CancellationToken()
            )
        );

        Assert.Equal(
            expected: "the cfwf MCP server's pr_list result is not in the expected shape",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData("""{"author":"someone","assignees":"bot-user"}""", true)]
    [InlineData("""{"author":"someone","assignees":"alice,Bot-User"}""", true)]
    [InlineData("""{"author":"bot-user","assignees":""}""", true)]
    [InlineData("""{"author":"APP/PRPIXIE","assignees":" , "}""", true)]
    [InlineData("""{"author":"bot-user","assignees":"alice"}""", false)]
    [InlineData("""{"author":"bot-user","assignees":"app/prpixie"}""", false)]
    [InlineData("""{"author":"someone","assignees":""}""", false)]
    [InlineData("""{"author":"-","assignees":""}""", false)]
    public async Task TheBotOwnsAPullRequestByItsAssigneesAsync(string view, bool expected)
    {
        FakeMcpToolCaller tools = new(result: view, error: null);

        bool owned = await new GitHubReader(tools).BotOwnsPullRequestAsync(
            repository: "org/repo",
            pullRequest: 7,
            me: "bot-user",
            creator: "app/prpixie",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: expected, actual: owned);
        Assert.Equal(expected: "pr_view", actual: tools.Tool);
    }

    [Theory]
    [InlineData("""{"pr":"org/repo#7"}""")]
    [InlineData("""{"author":"someone"}""")]
    [InlineData("""{"assignees":"bot-user"}""")]
    public async Task AnOwnerInAnotherShapeIsAFailedReadAsync(string view)
    {
        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            new GitHubReader(new FakeMcpToolCaller(result: view, error: null))
                .BotOwnsPullRequestAsync(
                    repository: "org/repo",
                    pullRequest: 7,
                    me: "bot-user",
                    creator: "app/prpixie",
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "the cfwf MCP server's pr_view result is not in the expected shape",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData("""{"author":"someone","assignees":["bot-user"]}""")]
    [InlineData("""{"author":5,"assignees":""}""")]
    public async Task AnOwnerThatIsNotTextIsAFailedReadAsync(string view)
    {
        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            new GitHubReader(new FakeMcpToolCaller(result: view, error: null))
                .BotOwnsPullRequestAsync(
                    repository: "org/repo",
                    pullRequest: 7,
                    me: "bot-user",
                    creator: "app/prpixie",
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(expected: "the cfwf MCP server's pr_view result is not valid JSON", actual: exception.Message);
    }

    private static Task<int?> ReadAsync(
        FakeMcpToolCaller tools,
        bool includeBlocked,
        CancellationToken cancellationToken
    )
    {
        return new GitHubReader(tools)
            .OwnOpenPullRequestAsync(
                repository: "org/repo",
                me: "bot-user",
                creator: "app/prpixie",
                includeBlocked: includeBlocked,
                cancellationToken: cancellationToken
            )
            .AsTask();
    }
}
