using System;
using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// report_unparseable_rate_limit, through a session death whose rate-limit message the tool could not parse
public sealed class TickRateLimitReportTests : TestBase
{
    private const string MESSAGE = "You have hit a limit we cannot read";

    [Fact]
    public async Task ANewTrackerIsFiledWhenNoneIsOpenAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "tool discovery issue-number-by-title", status: 0, output: "");

        await this.DieAsync(tools);

        string created = Assert.Single(tools.Calls, call =>
            call.StartsWith(value: "mcp tool github-api issue create", comparisonType: StringComparison.Ordinal)
        );
        Assert.Contains(expectedSubstring: MESSAGE, actualString: created, comparisonType: StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "--label AI-Work --priority Medium --body",
            actualString: created,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnOpenTrackerGetsACommentAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "tool discovery issue-number-by-title", status: 0, output: "42\n");
        tools.Answer(prefix: "tool discovery github-response-field", status: 0, output: "older report\n");

        await this.DieAsync(tools);

        Assert.Contains(tools.Calls, call =>
            call.StartsWith("mcp tool github-api issue comment 42", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(tools.Calls, call =>
            call.StartsWith("mcp tool github-api issue create", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task AMessageAlreadyReportedIsNotAppendedAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "tool discovery issue-number-by-title", status: 0, output: "42\n");
        tools.Answer(prefix: "tool discovery github-response-field", status: 0, output: "seen: " + MESSAGE + "\n");

        await this.DieAsync(tools);

        Assert.DoesNotContain(tools.Calls, call =>
            call.StartsWith("mcp tool github-api issue comment", StringComparison.Ordinal)
        );
        Assert.Contains(
            collection: tools.Lines,
            expected: "info Rate-limit message already reported in issue #42",
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ATrackerThatCannotBeLookedUpIsLeftAloneAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "mcp tool github-api issue list", status: 1);

        await this.DieAsync(tools);

        Assert.DoesNotContain(tools.Calls, call =>
            call.StartsWith("mcp tool github-api issue c", StringComparison.Ordinal)
        );
        Assert.Contains(
            expected: "warn Failed to look up the unparseable rate-limit tracking issue; "
                + "not reporting this message now",
            collection: tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AParsedRateLimitFilesNothingAsync()
    {
        FakeTickTools tools = new();

        await this.DieAsync(tools: tools, unparseable: "0");

        Assert.DoesNotContain(tools.Calls, call =>
            call.StartsWith("mcp tool github-api issue", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void TheBodyQuotesTheMessageAndItsContext()
    {
        string body = TickNotices.RateLimitBody(
            repository: TickCases.Repository,
            itemType: "Issue",
            itemId: "3",
            now: DateTimeOffset.FromUnixTimeSeconds(0),
            message: MESSAGE
        );

        Assert.Contains(
            expectedSubstring: "- Item: `Issue #3`",
            actualString: body,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "- Timestamp (UTC): `1970-01-01T00:00:00Z`",
            actualString: body,
            comparisonType: StringComparison.Ordinal
        );
        Assert.EndsWith(
            expectedEndString: "```\n" + MESSAGE + "\n```\n",
            actualString: body,
            comparisonType: StringComparison.Ordinal
        );
    }

    private ValueTask DieAsync(FakeTickTools tools, string unparseable = "1")
    {
        string[] fields = [.. Enumerable.Repeat(element: "", count: SessionAnswer.FieldCount)];
        fields[9] = "rate-limited";
        fields[10] = MESSAGE;
        fields[12] = unparseable;

        TickNotices notices = new(settings: TickCases.Settings(), board: new FakeTickBoard(), tools: tools);

        return notices.SessionDiedAsync(TickCases.Repository, "Issue", "3", fields, this.CancellationToken());
    }
}
