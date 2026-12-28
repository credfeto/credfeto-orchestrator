using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The tick's Discord notices (slice 128 of 128 of #252): the webhook each goes to, silence without one, the hourly
// dedup and its record only after a target took the notice, the lists of targets, and the no-work dedup
public sealed class TickNoticesTests : TestBase
{
    private const string SLOW_PULL_STATE = TickCases.STATE_DIR + "/.slow_pull_acme.state";

    [Theory]
    [InlineData("PullRequest", "", "", "", "https://hook/general")]
    [InlineData("PullRequest", "https://hook/blocked", "", "", "https://hook/blocked")]
    [InlineData("PullRequest", "https://hook/blocked", "https://hook/pr", "https://hook/issue", "https://hook/pr")]
    [InlineData("Issue", "https://hook/blocked", "https://hook/pr", "", "https://hook/blocked")]
    [InlineData("Issue", "https://hook/blocked", "https://hook/pr", "https://hook/issue", "https://hook/issue")]
    public async Task TheBlockedNoticeGoesToItsCategorysWebhookAsync(
        string itemType,
        string blocked,
        string pullRequest,
        string issue,
        string expected
    )
    {
        FakeTickTools tools = new();
        TickSettings settings = TickCases.Settings() with
        {
            DiscordWebhookBlocked = blocked,
            DiscordWebhookBlockedPr = pullRequest,
            DiscordWebhookBlockedIssue = issue,
        };

        await Notices(tools: tools, settings: settings)
            .BlockedItemAsync(
                repository: TickCases.Repository,
                itemType: itemType,
                itemId: "7",
                reason: "why",
                cancellationToken: this.CancellationToken()
            );

        string post = Assert.Single(tools.Posts);
        Assert.StartsWith(
            expectedStartString: expected + " ",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task WithoutAWebhookNothingIsReadOrSentAsync()
    {
        FakeTickTools tools = new();

        TickNotices notices = Notices(tools: tools, settings: TickCases.Settings(webhook: ""));
        await notices.BlockedItemAsync(
            repository: TickCases.Repository,
            itemType: "Issue",
            itemId: "7",
            reason: "why",
            cancellationToken: this.CancellationToken()
        );
        await notices.SlowPullAsync(owner: "acme", seconds: "90", baseline: "10", this.CancellationToken());
        await notices.NoWorkAsync(owner: "acme", counters: null, itemsJson: "[]", this.CancellationToken());

        Assert.Empty(tools.Calls);
        Assert.Empty(tools.Posts);
        Assert.Empty(tools.FileTexts);
    }

    [Fact]
    public async Task TheBlockedNoticeIsSentOncePerSpellWithTheItemsDetailsAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(
            prefix: "mcp tool github-api issue view 7",
            status: 0,
            output: """{"title":"Widget fails","labels":[{"name":"High"}],"comments":[{"body":"last word"}]}"""
        );
        FakeTickBoard board = new();
        board.Substatuses["7"] = "Development";
        TickNotices notices = Notices(tools: tools, settings: TickCases.Settings(), board: board);

        await notices.BlockedItemAsync(TickCases.Repository, "Issue", "7", "", this.CancellationToken());
        await notices.BlockedItemAsync(TickCases.Repository, "Issue", "7", "", this.CancellationToken());

        string post = Assert.Single(tools.Posts);
        Assert.Contains(
            expectedSubstring: "Blocked: Widget fails",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(expectedSubstring: "last word", actualString: post, comparisonType: StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"High\"", actualString: post, comparisonType: StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "\"Development\"",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: "blocked\n", actual: tools.FileTexts[TickCases.SESSION_DIR + "/Issue_7.blocked"]);
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(3599, false)]
    [InlineData(3600, true)]
    [InlineData(7200, true)]
    public async Task AnHourlyNoticeIsSentOnceAnHourAsync(long secondsAgo, bool sent)
    {
        FakeTickTools tools = new();
        string recorded = (tools.Clock - secondsAgo).ToString(System.Globalization.CultureInfo.InvariantCulture);
        tools.FileTexts[SLOW_PULL_STATE] = recorded + "\n";

        await Notices(tools: tools, settings: TickCases.Settings())
            .SlowPullAsync(owner: "acme", seconds: "90", baseline: "10", this.CancellationToken());

        Assert.Equal(expected: sent ? 1 : 0, actual: tools.Posts.Count);
        Assert.Equal(expected: sent ? "1766000000\n" : recorded + "\n", actual: tools.FileTexts[SLOW_PULL_STATE]);
    }

    [Fact]
    public async Task AFailedPostIsNotRecordedAsync()
    {
        FakeTickTools tools = new();
        _ = tools.FailingUrls.Add("https://hook/general");

        await Notices(tools: tools, settings: TickCases.Settings())
            .SlowPullAsync(owner: "acme", seconds: "90", baseline: "10", this.CancellationToken());

        Assert.Single(tools.Posts);
        Assert.False(condition: tools.FileTexts.ContainsKey(SLOW_PULL_STATE), userMessage: "nothing recorded");
        Assert.Equal(expected: ["warn Discord webhook notification failed"], actual: tools.Lines);
    }

    [Fact]
    public async Task EveryTargetOfAListIsTriedAndOneSuccessRecordsAsync()
    {
        FakeTickTools tools = new();
        _ = tools.FailingUrls.Add("https://a");

        await Notices(
                tools: tools,
                settings: TickCases.Settings() with
                {
                    DiscordWebhookSlowPull = "https://a\thttps://b",
                }
            )
            .SlowPullAsync(owner: "acme", seconds: "90", baseline: "10", this.CancellationToken());

        List<string> targets = [.. tools.Posts.Select(static post => post.Split(' ')[0])];
        Assert.Equal(expected: ["https://a", "https://b"], actual: targets);
        Assert.Equal(expected: ["warn Discord webhook notification failed (target 1 of 2)"], actual: tools.Lines);
        Assert.Equal(expected: "1766000000\n", actual: tools.FileTexts[SLOW_PULL_STATE]);
    }

    [Fact]
    public async Task TheSameNoWorkNoticeIsSentOnceAnHourAndAChangedOneAtOnceAsync()
    {
        FakeTickTools tools = new();
        TickNotices notices = Notices(tools: tools, settings: TickCases.Settings());
        TickCounters counters = new() { Blocked = 2 };
        string items = notices.SerializeItemStatusLog([
            notices.RecordItemStatus(itemType: "Issue", itemId: "4", itemRepo: "acme/widgets", reason: "unchanged"),
        ]);

        await notices.NoWorkAsync(owner: "acme", counters: counters, itemsJson: items, this.CancellationToken());
        tools.Clock += 60;
        await notices.NoWorkAsync(owner: "acme", counters: counters, itemsJson: items, this.CancellationToken());
        Assert.Single(tools.Posts);

        counters.Unchanged = 1;
        await notices.NoWorkAsync(owner: "acme", counters: counters, itemsJson: items, this.CancellationToken());
        Assert.Equal(expected: 2, actual: tools.Posts.Count);
        Assert.Contains(
            expectedSubstring: "unchanged: 1",
            actualString: tools.Posts[1],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "Issue #4 in acme/widgets",
            actualString: tools.Posts[1],
            comparisonType: StringComparison.Ordinal
        );

        tools.Clock += 3600;
        await notices.NoWorkAsync(owner: "acme", counters: counters, itemsJson: items, this.CancellationToken());
        Assert.Equal(expected: 3, actual: tools.Posts.Count);
    }

    [Fact]
    public async Task TheNoWorkRecordIsWrittenEvenWhenThePostFailsAsync()
    {
        FakeTickTools tools = new();
        _ = tools.FailingUrls.Add("https://hook/general");
        TickNotices notices = Notices(tools: tools, settings: TickCases.Settings());

        await notices.NoWorkAsync(owner: "", counters: null, itemsJson: "[]", this.CancellationToken());
        await notices.NoWorkAsync(owner: "", counters: null, itemsJson: "[]", this.CancellationToken());

        Assert.Single(tools.Posts);
        Assert.EndsWith(
            expectedEndString: "\n1766000000\n",
            actualString: tools.FileTexts[TickCases.STATE_DIR + "/.no_work__global.state"],
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AWaitingNoticeIsLatchedUntilStartClearsItAsync()
    {
        FakeTickTools tools = new();
        FakeTickBoard board = new();
        board.Substatuses["9"] = "Human Review";
        TickNotices notices = Notices(tools: tools, settings: TickCases.Settings(), board: board);

        await this.WorkItemAsync(notices: notices, kind: "waiting");
        await this.WorkItemAsync(notices: notices, kind: "waiting");
        Assert.Single(tools.Posts);
        Assert.True(
            condition: tools.FileTexts.ContainsKey(TickCases.STATE_DIR + "/.work_item_waiting_acme_widgets_9.state"),
            userMessage: "latched"
        );

        await this.WorkItemAsync(notices: notices, kind: "start");
        Assert.False(
            condition: tools.FileTexts.ContainsKey(TickCases.STATE_DIR + "/.work_item_waiting_acme_widgets_9.state"),
            userMessage: "start clears the latch"
        );
        await this.WorkItemAsync(notices: notices, kind: "waiting");
        Assert.Equal(expected: 3, actual: tools.Posts.Count);
        Assert.Contains(
            expectedSubstring: "\"In Progress\"",
            actualString: tools.Posts[0],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\"High\"",
            actualString: tools.Posts[0],
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AReviewRoundIsCountedFromTheCommentsAsync()
    {
        FakeTickTools tools = new();
        FakeTickBoard board = new();
        board.Substatuses["9"] = "AI Review";

        await Notices(tools: tools, settings: TickCases.Settings(), board: board)
            .WorkItemAsync(
                repository: TickCases.Repository,
                kind: "resume",
                itemType: "PullRequest",
                itemId: "9",
                title: "Widget",
                priority: "1",
                branch: "feature",
                progress: "",
                overall: "3 / 10",
                commentsJson: """[{"body":"Code review round 1"},{"body":"x"},{"body":"Code review round 2"}]""",
                cancellationToken: this.CancellationToken()
            );

        string post = Assert.Single(tools.Posts);
        Assert.Contains(
            expectedSubstring: "AI Review (round 2 of 5)",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(expectedSubstring: "\"Running\"", actualString: post, comparisonType: StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"Low\"", actualString: post, comparisonType: StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "3 / 10", actualString: post, comparisonType: StringComparison.Ordinal);
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public async Task WithoutTheCallersCommentsTheReadIsTriedAgainAfterTheDelayAsync()
    {
        FakeTickTools tools = new();
        tools.AnswerOnce(prefix: "mcp tool github-api pr view 9", status: 1);
        tools.AnswerOnce(prefix: "mcp tool github-api pr view 9", status: 1);
        tools.Answer(
            prefix: "mcp tool github-api pr view 9",
            status: 0,
            output: """{"comments":[{"body":"Code review round 1"},{"body":"x"}]}"""
        );

        string post = await this.ReviewRoundPostAsync(tools);

        Assert.Equal(
            expected:
            [
                "mcp tool github-api pr view 9 --repo acme/widgets --json comments",
                "sleep 2",
                "mcp tool github-api pr view 9 --repo acme/widgets --json comments",
                "sleep 2",
                "mcp tool github-api pr view 9 --repo acme/widgets --json comments",
            ],
            actual: tools.Calls
        );
        Assert.Contains(
            expectedSubstring: "AI Review (round 1 of 5)",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task CommentsThatCannotBeReadCountNoRoundsAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "mcp tool github-api pr view 9", status: 1);

        string post = await this.ReviewRoundPostAsync(tools);

        Assert.Equal(
            expected: 3,
            actual: tools.Calls.Count(static call =>
                call.StartsWith("mcp tool github-api pr view 9", StringComparison.Ordinal)
            )
        );
        Assert.Equal(
            expected: 2,
            actual: tools.Calls.Count(static call => StringComparer.Ordinal.Equals(x: call, y: "sleep 2"))
        );
        Assert.Equal(expected: "sleep 2", actual: tools.Calls[1]);
        Assert.Contains(
            expectedSubstring: "AI Review (round 0 of 5)",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnUnknownWorkItemKindOnlyWarnsAsync()
    {
        FakeTickTools tools = new();

        await this.WorkItemAsync(notices: Notices(tools: tools, settings: TickCases.Settings()), kind: "other");

        Assert.Empty(tools.Posts);
        Assert.Equal(expected: ["warn Discord: unknown notification type 'other'"], actual: tools.Lines);
    }

    [Theory]
    [InlineData("claude-error", "", "Claude Error: acme/widgets")]
    [InlineData("pull-failed", "", "Image Pull Failed: acme/widgets")]
    [InlineData("rate-limited", "1766003600", "<t:1766003600:R>")]
    [InlineData("host-health", "gpg_agent_down", "Host Health: gpg_agent_down")]
    public async Task ASessionsDeathSendsItsKindsNoticeAsync(string kind, string extra, string expected)
    {
        FakeTickTools tools = new();
        string[] fields = [.. Enumerable.Repeat(element: "", count: SessionAnswer.FieldCount)];
        fields[9] = kind;
        fields[10] = "it went wrong";
        fields[11] = extra;

        await Notices(tools: tools, settings: TickCases.Settings())
            .SessionDiedAsync(TickCases.Repository, "Issue", "3", fields, this.CancellationToken());

        string post = Assert.Single(tools.Posts);
        Assert.Contains(expectedSubstring: expected, actualString: post, comparisonType: StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "it went wrong",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AStalledSessionsMessageIsRedactedAsync()
    {
        FakeTickTools tools = new();

        await Notices(tools: tools, settings: TickCases.Settings() with { DiscordWebhookPermissions = "https://perm" })
            .SessionStalledAsync(
                TickCases.Repository,
                "Issue",
                "3",
                "2",
                "gh",
                "token ghp_abcdefghijklmnopqrstuvwxyz gone",
                this.CancellationToken()
            );

        string post = Assert.Single(tools.Posts);
        Assert.StartsWith(
            expectedStartString: "https://perm ",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: "ghp_abc",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task PermissionDenialsAreDedupedPerRepositoryAsync()
    {
        FakeTickTools tools = new();
        TickNotices notices = Notices(tools: tools, settings: TickCases.Settings());

        await notices.PermissionDenialsAsync(
            TickCases.Repository,
            "Issue",
            "3",
            "- Bash: rm",
            "1",
            this.CancellationToken()
        );
        await notices.PermissionDenialsAsync(
            TickCases.Repository,
            "Issue",
            "4",
            "- Bash: rm",
            "1",
            this.CancellationToken()
        );

        string post = Assert.Single(tools.Posts);
        Assert.Contains(
            expectedSubstring: "Permission Denials (1): acme/widgets",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
        Assert.True(
            condition: tools.FileTexts.ContainsKey(TickCases.STATE_DIR + "/.permission_denials_acme_widgets.state"),
            userMessage: "recorded per repository"
        );
    }

    [Fact]
    public async Task TheLowDiskSpaceNoticeShowsWholeGigabytesAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "tool config disk-space", status: 0, output: "3145728\n");

        await Notices(tools: tools, settings: TickCases.Settings())
            .LowDiskSpaceAsync(owner: "acme", this.CancellationToken());

        string post = Assert.Single(tools.Posts);
        Assert.Contains(
            expectedSubstring: "Low Disk Space [acme]",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(expectedSubstring: "3 GB", actualString: post, comparisonType: StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "10 GB", actualString: post, comparisonType: StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePrioritiesNoticeIsSharedByEveryOwnerAsync()
    {
        FakeTickTools tools = new();
        TickNotices notices = Notices(tools: tools, settings: TickCases.Settings());

        await notices.PrioritiesUnreachableAsync(owner: "acme", this.CancellationToken());
        await notices.PrioritiesUnreachableAsync(owner: "other", this.CancellationToken());

        string post = Assert.Single(tools.Posts);
        Assert.Contains(
            expectedSubstring: "https://priorities/feed",
            actualString: post,
            comparisonType: StringComparison.Ordinal
        );
        Assert.True(
            condition: tools.FileTexts.ContainsKey(TickCases.STATE_DIR + "/.priorities_unreachable__global.state"),
            userMessage: "one shared key"
        );
    }

    [Fact]
    public void TheItemStatusLogIsOneJsonArray()
    {
        TickNotices notices = Notices(tools: new(), settings: TickCases.Settings());
        string first = notices.RecordItemStatus(itemType: "Issue", itemId: "1", itemRepo: "a/b", reason: "why");

        Assert.Equal(expected: """{"type":"Issue","id":"1","repo":"a/b","reason":"why"}""", actual: first);
        Assert.Equal(expected: "[" + first + "," + first + "]", actual: notices.SerializeItemStatusLog([first, first]));
        Assert.Equal(expected: "[]", actual: notices.SerializeItemStatusLog([]));
    }

    // The resume notice of pull request 9 in AI Review without the caller's comments: the one post it sends
    private async Task<string> ReviewRoundPostAsync(FakeTickTools tools)
    {
        FakeTickBoard board = new();
        board.Substatuses["9"] = "AI Review";

        await Notices(tools: tools, settings: TickCases.Settings(), board: board)
            .WorkItemAsync(
                repository: TickCases.Repository,
                kind: "resume",
                itemType: "PullRequest",
                itemId: "9",
                title: "Widget",
                priority: "1",
                branch: "feature",
                progress: "",
                overall: "",
                commentsJson: "",
                cancellationToken: this.CancellationToken()
            );

        return Assert.Single(tools.Posts);
    }

    private ValueTask WorkItemAsync(TickNotices notices, string kind)
    {
        return notices.WorkItemAsync(
            repository: TickCases.Repository,
            kind: kind,
            itemType: "PullRequest",
            itemId: "9",
            title: "Widget",
            priority: "3",
            branch: "",
            progress: "Waiting on human review",
            overall: "",
            commentsJson: "",
            cancellationToken: this.CancellationToken()
        );
    }

    private static TickNotices Notices(FakeTickTools tools, TickSettings settings, FakeTickBoard? board = null)
    {
        return new(settings: settings, board: board ?? new FakeTickBoard(), tools: tools);
    }
}
