using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// apply_blocked_label_with_reason for the tick (slice 128 of 128 of #252): a confirmed label gets the reason as a
// comment, the forgiveness marker when the item is at a cap, and the notice; an unconfirmed one gets the notice only
public sealed class TickBlockedTests : TestBase
{
    private const string LIVE = "--json labels --jq [.labels[].name] | index(\"Blocked\") != null";

    [Fact]
    public async Task AConfirmedLabelGetsTheCommentTheMarkAndTheNoticeAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "mcp tool github-api pr view 5", status: 0, output: "true\n");
        tools.Answer(prefix: "tool state invocations", status: 0, output: "10 0");
        FakeTickNotices notices = new();

        bool applied = await this.ApplyAsync(tools: tools, notices: notices, itemType: "PullRequest", itemId: "5");

        Assert.True(condition: applied, userMessage: "confirmed");
        Assert.Equal(
            expected:
            [
                "mcp tool github-api pr edit 5 --repo acme/widgets --add-label Blocked",
                "mcp tool github-api pr view 5 --repo acme/widgets " + LIVE,
                "mcp tool github-api pr comment 5 --repo acme/widgets --body the reason",
                "tool state invocations --session-dir "
                    + TickCases.SESSION_DIR
                    + " --type PullRequest --id 5 --ctype  --collate ",
                "tool state mark --session-dir "
                    + TickCases.SESSION_DIR
                    + " --type PullRequest --id 5 --kind runaway-blocked",
            ],
            actual: tools.Calls
        );
        Assert.Equal(expected: ["blocked PullRequest 5 the reason"], actual: notices.Sent);
    }

    [Theory]
    [InlineData("7 3", false)]
    [InlineData("8 0", true)]
    [InlineData("7 4", true)]
    [InlineData("7 2", false)]
    public async Task OnlyAnIssueAtACapIsMarkedAsync(string counts, bool marked)
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "mcp tool github-api issue view 5", status: 0, output: "true\n");
        tools.Answer(prefix: "tool state invocations", status: 0, output: counts);

        _ = await this.ApplyAsync(tools: tools, notices: new(), itemType: "Issue", itemId: "5");

        Assert.Equal(
            expected: marked,
            actual: tools.Calls.Exists(static call =>
                call.StartsWith("tool state mark", System.StringComparison.Ordinal)
            )
        );
    }

    [Fact]
    public async Task UnreadableCountersLeaveTheMarkerUnwrittenAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "mcp tool github-api issue view 5", status: 0, output: "true\n");
        tools.Answer(prefix: "tool state invocations", status: 2);

        _ = await this.ApplyAsync(tools: tools, notices: new(), itemType: "Issue", itemId: "5");

        Assert.Equal(
            expected:
            [
                "warn Could not read the invocation counters of Issue #5 in"
                    + " acme/widgets: the runaway-blocked marker is not"
                    + " written this time",
            ],
            actual: tools.Lines
        );
    }

    [Fact]
    public async Task ALabelNotConfirmedIsCreatedAndTriedOnceMoreThenOnlyNotifiedAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "mcp tool github-api issue view 5", status: 0, output: "false\n");
        FakeTickNotices notices = new();

        bool applied = await this.ApplyAsync(tools: tools, notices: notices, itemType: "Issue", itemId: "5");

        Assert.False(condition: applied, userMessage: "not confirmed");
        Assert.Equal(
            expected:
            [
                "mcp tool github-api issue edit 5 --repo acme/widgets --add-label Blocked",
                "mcp tool github-api issue view 5 --repo acme/widgets " + LIVE,
                "mcp tool github-api label create Blocked --repo acme/widgets --color d73a4a --description Needs human attention",
                "mcp tool github-api issue edit 5 --repo acme/widgets --add-label Blocked",
                "mcp tool github-api issue view 5 --repo acme/widgets " + LIVE,
            ],
            actual: tools.Calls
        );
        Assert.Equal(
            expected: ["warn Failed to verify Blocked label on Issue #5 in acme/widgets after retry"],
            actual: tools.Lines
        );
        Assert.Equal(expected: ["blocked Issue 5 the reason"], actual: notices.Sent);
    }

    private ValueTask<bool> ApplyAsync(FakeTickTools tools, FakeTickNotices notices, string itemType, string itemId)
    {
        return new TickBlocked(settings: TickCases.Settings(), notices: notices, tools: tools).ApplyWithReasonAsync(
            repository: TickCases.Repository,
            itemType: itemType,
            itemId: itemId,
            itemRepo: "acme/widgets",
            reason: "the reason",
            cancellationToken: this.CancellationToken()
        );
    }
}
