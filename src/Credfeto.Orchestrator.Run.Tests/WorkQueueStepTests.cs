using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The work queue after the login (slice 116 of ~122): main's "Fetching priorities" line, lib/github's read_work_queue
// and main's handling of what it returned, as oneshot ran them
public sealed class WorkQueueStepTests : TestBase
{
    private const string QUEUE = "discovery work-queue";

    private const string WHOAMI = "github whoami";

    private const string FETCHING = "info Fetching priorities from file:///f/feed.json...";

    private const string QUEUE_CALL =
        "tool discovery work-queue --url file:///f/feed.json --user steward --owner acme --skip-repos  --attempts 3"
        + " --delay-secs 2 >/tmp/tmp.q";

    private const string LIST_DIES = "die Failed to read the work list from priorities";

    private const string FETCH_DIES = "die Failed to fetch priorities from file:///f/feed.json";

    private const string UNREADABLE =
        "warn /t/tool discovery work-queue printed an answer the shell cannot read — cannot read the work list";

    // Two items, one Issue and one pull request, and one ORCHESTRATOR_SKIP_REPOS entry that is not owner/name
    private const string TWO_ITEMS =
        "ok\02\0[{\"id\":1},{\"id\":2}]\01\0bad\0"
        + "1\0Issue\0acme/a\05\0"
        + "2\0PullRequest\0acme/b\03\0"
        + "ok\0bad-type\0";

    [Fact]
    public async Task AListItReadIsHandedBackWithTheLoginAsync()
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, status: 0, output: TWO_ITEMS);

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Null(outcome.StopStatus);
        Assert.Equal(expected: 10, actual: outcome.Descriptor);
        Assert.Equal(expected: "steward", actual: Encoding.UTF8.GetString(outcome.Login.Span));
        Assert.Equal(
            expected: ["$(mktemp)", QUEUE_CALL, "hand-back /tmp/tmp.q", "rm -f /tmp/tmp.q", "keep 10"],
            actual: tools.Calls
        );
        Assert.Equal(expected: [FETCHING], actual: log.Lines);
    }

    [Fact]
    public async Task AnEmptyListIsHandedBackForTheShellsNoWorkPathAsync()
    {
        FakeStartUpTools tools = new();

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Null(outcome.StopStatus);
        Assert.Equal(expected: 10, actual: outcome.Descriptor);
        Assert.Equal(expected: [FETCHING], actual: log.Lines);
    }

    [Fact]
    public async Task ALoginStillEmptyIsAskedForAgainWithoutMainsWarningAsync()
    {
        FakeStartUpTools tools = new();
        tools.ToolAnswers[WHOAMI] = new([FakeStartUpTools.Answer(status: 1, output: string.Empty)]);

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: string.Empty);

        Assert.Null(outcome.StopStatus);
        Assert.True(condition: outcome.Login.IsEmpty, userMessage: "no login was found");
        Assert.Equal(
            expected:
            [
                "tool github whoami",
                "tool github whoami",
                "tool github whoami",
                "$(mktemp)",
                "tool discovery work-queue --url file:///f/feed.json --owner acme --skip-repos  --attempts 3"
                    + " --delay-secs 2 >/tmp/tmp.q",
                "hand-back /tmp/tmp.q",
                "rm -f /tmp/tmp.q",
                "keep 10",
            ],
            actual: tools.Calls
        );
        Assert.Equal(
            expected: [FETCHING, "warn Failed to determine current GitHub user after 3 attempt(s)"],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task ALoginFoundTheSecondTimeIsSentAndHandedBackAsync()
    {
        FakeStartUpTools tools = new();
        tools.ToolAnswers[WHOAMI] = new([
            FakeStartUpTools.Answer(status: 1, output: string.Empty),
            FakeStartUpTools.Answer(status: 0, output: "steward\n\n"),
        ]);

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: string.Empty);

        Assert.Equal(expected: "steward", actual: Encoding.UTF8.GetString(outcome.Login.Span));
        Assert.Contains(collection: tools.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(x: call, y: QUEUE_CALL)
        );
        Assert.Equal(expected: "steward", actual: tools.Assigned["_GH_ME"]);
        Assert.Equal(expected: [FETCHING], actual: log.Lines);
    }

    [Fact]
    public async Task NoTemporaryFileDiesWithoutReadingAsync()
    {
        FakeStartUpTools tools = new() { Mktemp = FakeStartUpTools.Answer(status: 1, output: string.Empty) };

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.Equal(expected: ["$(mktemp)"], actual: tools.Calls);
        Assert.Equal(expected: [FETCHING, LIST_DIES], actual: log.Lines);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(127)]
    public async Task AReadThatFailsDiesAndRemovesTheFileAsync(int status)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, status: status, output: TWO_ITEMS);

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.Equal(expected: ["$(mktemp)", QUEUE_CALL, "rm -f /tmp/tmp.q"], actual: tools.Calls);
        Assert.Equal(
            expected:
            [
                FETCHING,
                $"warn /t/tool discovery work-queue failed (exit {status}) — cannot read the work list",
                LIST_DIES,
            ],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task AFileTheReadCannotWriteIsExitOneAsync()
    {
        FakeStartUpTools tools = new();
        tools.Unwritable.Add("/tmp/tmp.q");

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.Equal(
            expected: "warn /t/tool discovery work-queue failed (exit 1) — cannot read the work list",
            actual: log.Lines[1]
        );
    }

    [Fact]
    public async Task AnUnreachableFeedWarnsSendsTheNoticeAndDiesAsync()
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, status: 0, output: "unreachable\0file:///asked\0");

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            login: "steward",
            settings: new(WebhookUrl: "https://hook/1"u8.ToArray(), Exports: [], Sets: [])
        );

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.Equal(
            expected:
            [
                "$(mktemp)",
                QUEUE_CALL,
                "hand-back /tmp/tmp.q",
                "rm -f /tmp/tmp.q",
                "discord payload priorities-unreachable --title Priorities API Unreachable [acme]"
                    + " --url file:///f/feed.json --attempts 3",
            ],
            actual: tools.Calls[..5]
        );
        Assert.Contains(collection: tools.Calls, filter: static call =>
            call.StartsWith(value: "curl ", comparisonType: StringComparison.Ordinal)
        );
        Assert.Equal(
            expected: "record /state /state/.priorities_unreachable__global.state 1766000000\n",
            actual: tools.Calls[^2]
        );
        Assert.Equal(expected: "close 10", actual: tools.Calls[^1]);
        Assert.Equal(
            expected: [FETCHING, "warn Failed to fetch priorities from file:///asked after 3 attempt(s)", FETCH_DIES],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task ThePrioritiesRetryValuesAreSentAsGivenAsync()
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, status: 0, output: "unreachable\0file:///asked\0");

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            login: "steward",
            settings: new(WebhookUrl: "https://hook/1"u8.ToArray(), Exports: [], Sets: []),
            attempts: "17",
            delay: "40"
        );

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.Equal(
            expected:
            [
                "$(mktemp)",
                "tool discovery work-queue --url file:///f/feed.json --user steward --owner acme --skip-repos "
                    + " --attempts 17 --delay-secs 40 >/tmp/tmp.q",
                "hand-back /tmp/tmp.q",
                "rm -f /tmp/tmp.q",
                "discord payload priorities-unreachable --title Priorities API Unreachable [acme]"
                    + " --url file:///f/feed.json --attempts 17",
            ],
            actual: tools.Calls[..5]
        );
        Assert.Equal(
            expected: [FETCHING, "warn Failed to fetch priorities from file:///asked after 17 attempt(s)", FETCH_DIES],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task AnUnreachableFeedWithoutAWebhookOnlyDiesAsync()
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, status: 0, output: "unreachable\0file:///asked\0");

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: string.Empty, owner: "");

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith(value: "discord", comparisonType: StringComparison.Ordinal)
        );
        Assert.Equal(expected: FETCH_DIES, actual: log.Lines[^1]);
    }

    [Fact]
    public async Task AnUnreachableNoticeRecordedRecentlyIsNotSentAgainAsync()
    {
        FakeStartUpTools tools = new();
        tools.Files["/state/.priorities_unreachable__global.state"] = "1765999000\n"u8.ToArray();
        Answer(tools: tools, status: 0, output: "unreachable\0u\0");

        (WorkQueueOutcome outcome, _) = await this.RunAsync(
            tools: tools,
            login: "steward",
            settings: new(WebhookUrl: "https://hook/1"u8.ToArray(), Exports: [], Sets: [])
        );

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith(value: "discord", comparisonType: StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task AnUnparseableFeedWarnsAndDiesAsync()
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, status: 0, output: "unparseable\0file:///asked\0");

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.Equal(
            expected: [FETCHING, "warn Failed to parse priorities JSON from file:///asked", FETCH_DIES],
            actual: log.Lines
        );
        Assert.Equal(expected: "close 10", actual: tools.Calls[^1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ok")]
    [InlineData("ok\0")]
    [InlineData("ok\00\0[]\0")]
    [InlineData("ok\00\0[]\01\0bad\0")]
    [InlineData("ok\01\0[]\00\0")]
    [InlineData("ok\00\0[]\00\0extra\0")]
    [InlineData("ok\000\0[]\00\0")]
    [InlineData("ok\00\0[]\000\0")]
    [InlineData("ok\0+0\0[]\00\0")]
    [InlineData("ok\0 0\0[]\00\0")]
    [InlineData("ok\0x\0[]\00\0")]
    [InlineData("ok\01234567890\0[]\00\0")]
    [InlineData("Ok\00\0[]\00\0")]
    [InlineData("unreachable\0u\0x\0")]
    [InlineData("unreachable\0")]
    [InlineData("unparseable\0u\0\0")]
    [InlineData("ok\01\0[]\00\01\0Issue\0a/b\01\0maybe\0")]
    [InlineData("ok\01\0[]\00\01\0Issue\0a/b\01\0ok \0")]
    [InlineData("ok\01\0[]\00\01\0Issue\0a/b\01\0\0")]
    [InlineData("ok\01\0[]\00\01\0Issue\0a/b\01\0")]
    [InlineData("ok\02\0[]\00\01\0Issue\0a/b\01\0ok\0")]
    [InlineData("ok\0١\0[]\00\0")]
    [InlineData("ok\01\0[]\00\01\0Issue\0a/b\01\0approved\0")]
    [InlineData("ok\01\0[]\00\01\0Issue\0a/b\01\0plan-approved\0")]
    [InlineData("ok\01\0[]\00\01\0Issue\0a/b\01\0OK\0")]
    public async Task AnAnswerTheShellCannotReadDiesAsync(string answer)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, status: 0, output: answer);

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.Equal(expected: [FETCHING, UNREADABLE, LIST_DIES], actual: log.Lines);
    }

    [Theory]
    [InlineData("ok\00\0[]\00\0")]
    [InlineData("ok\00\0[]\00")]
    [InlineData("ok\01\0[]\00\0x\0\n\0\0\0skip-setting\0")]
    [InlineData("ok\01\0[]\01\0e\0x\0\n\0\0\0bad-repo")]
    [InlineData(TWO_ITEMS)]
    public async Task AnAnswerTheShellReadsIsHandedBackAsync(string answer)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, status: 0, output: answer);

        (WorkQueueOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Null(outcome.StopStatus);
        Assert.Equal(expected: [FETCHING], actual: log.Lines);
    }

    [Fact]
    public async Task AnAnswerThatCannotBeOpenedAgainIsNotHandedBackAsync()
    {
        FakeStartUpTools tools = new() { HandBackDescriptor = -1 };

        (WorkQueueOutcome outcome, _) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Null(outcome.StopStatus);
        Assert.Equal(expected: -1, actual: outcome.Descriptor);
    }

    [Fact]
    public async Task AnAnswerThatCannotBeKeptAcrossTheExecIsClosedAndNotHandedBackAsync()
    {
        FakeStartUpTools tools = new() { KeepsAcrossExec = false };

        (WorkQueueOutcome outcome, _) = await this.RunAsync(tools: tools, login: "steward");

        Assert.Null(outcome.StopStatus);
        Assert.Equal(expected: -1, actual: outcome.Descriptor);
        Assert.Equal(expected: ["keep 10", "close 10"], actual: tools.Calls[^2..]);
    }

    [Fact]
    public async Task TheEnvFilesSkipSettingWinsOverTheEnvironmentsAsync()
    {
        FakeStartUpTools tools = new();
        tools.Variables["ORCHESTRATOR_SKIP_REPOS"] = "from/env";

        _ = await this.RunAsync(
            tools: tools,
            login: "steward",
            settings: new(
                WebhookUrl: ReadOnlyMemory<byte>.Empty,
                Exports: [],
                Sets:
                [
                    new(Name: "ORCHESTRATOR_SKIP_REPOS", Value: "first/one"u8.ToArray()),
                    new(Name: "ORCHESTRATOR_SKIP_REPOS", Value: ""u8.ToArray()),
                ]
            )
        );

        Assert.Contains(collection: tools.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(
                x: call,
                y: "tool discovery work-queue --url file:///f/feed.json --user steward --owner acme --skip-repos "
                    + " --attempts 3 --delay-secs 2 >/tmp/tmp.q"
            )
        );
    }

    [Fact]
    public async Task TheEnvironmentsSkipSettingIsSentWithoutAnEnvFileOneAsync()
    {
        FakeStartUpTools tools = new();
        tools.Variables["ORCHESTRATOR_SKIP_REPOS"] = "a/b c";

        _ = await this.RunAsync(tools: tools, login: string.Empty, owner: string.Empty);

        Assert.Contains(collection: tools.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(
                x: call,
                y: "tool discovery work-queue --url file:///f/feed.json --user steward --skip-repos a/b c --attempts 3"
                    + " --delay-secs 2 >/tmp/tmp.q"
            )
        );
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("a", "<a>")]
    [InlineData("a\0", "<a>")]
    [InlineData("\0", "<>")]
    [InlineData("a\0\0b", "<a>|<>|<b>")]
    [InlineData("\0\0", "<>|<>")]
    public static void TheAnswerIsSplitAsMapfileSplitsIt(string content, string joined)
    {
        IReadOnlyList<byte[]> records = WorkQueueStep.Records(Encoding.UTF8.GetBytes(content));

        Assert.Equal(
            expected: joined,
            actual: string.Join(
                separator: '|',
                values: records.Select(static r => "<" + Encoding.UTF8.GetString(r) + ">")
            )
        );
    }

    private static void Answer(FakeStartUpTools tools, int status, string output)
    {
        tools.ToolAnswers[QUEUE] = new([FakeStartUpTools.Answer(status: status, output: output)]);
    }

    private static StartUpValues Values(string owner, string attempts, string delay)
    {
        return new StartUpValues(
            Command: "/t/tool"u8.ToArray(),
            EnvFile: "/c/.env"u8.ToArray(),
            OneshotDirectory: "/o",
            CheckoutDirectory: "/o",
            OneshotDirectoryBytes: "/o"u8.ToArray(),
            CheckoutDirectoryBytes: "/o"u8.ToArray(),
            User: "me",
            StateDirectory: "/state",
            Owner: owner,
            Path: "/p",
            Home: null,
            SshAuthSock: null,
            ConfigDirectory: "/c",
            ConfigDirectoryBytes: "/c"u8.ToArray(),
            SshAuthSockBytes: null,
            BlockedSignals: 0,
            Work: "/w",
            RetentionDays: "30"
        )
        {
            StatusUrl = "https://status/summary.json"u8.ToArray(),
            McpUrl = "https://mcp/mcp"u8.ToArray(),
            LoginAttempts = "3",
            LoginDelay = "0",
            PrioritiesUrl = "file:///f/feed.json"u8.ToArray(),
            PrioritiesAttempts = attempts,
            PrioritiesDelay = delay,
        };
    }

    private async Task<(WorkQueueOutcome Outcome, FakeBashLog Log)> RunAsync(
        FakeStartUpTools tools,
        string login,
        string owner = "acme",
        EnvSettings? settings = null,
        string attempts = "3",
        string delay = "2"
    )
    {
        FakeBashLog log = new();
        WorkQueueOutcome outcome = await new WorkQueueStep(
            tools: tools,
            log: log,
            gitHub: new(tools: tools, log: log)
        ).RunAsync(
            values: Values(owner: owner, attempts: attempts, delay: delay),
            settings: settings ?? EnvSettings.None,
            login: Encoding.UTF8.GetBytes(login),
            cancellationToken: this.CancellationToken()
        );

        return (outcome, log);
    }
}
