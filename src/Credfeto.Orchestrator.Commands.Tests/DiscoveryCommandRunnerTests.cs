using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;
using Credfeto.Orchestrator.GitHub;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

public sealed class DiscoveryCommandRunnerTests : TestBase
{
    private const string FEED = "https://feed.example/priorities";
    private const string STATUS = "https://status.example/summary.json";

    [Fact]
    public async Task ThePrioritiesArePrintedWithANewlineAsync()
    {
        Result result = await RunAsync(
            urls: new("""{"priorities":[{"id":1,"status":"Open","isOnHold":false}]}"""),
            args: ["discovery", "priorities", "--url", FEED],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: new(ExitCode: 0, Output: "[{\"id\":1,\"status\":\"Open\",\"isOnHold\":false}]\n", Error: ""),
            actual: result
        );
    }

    [Fact]
    public async Task AFeedWithoutAJsonValuePrintsNothingAsync()
    {
        Result result = await RunAsync(
            urls: new(""),
            args: ["discovery", "priorities", "--url", FEED],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: new(ExitCode: 0, Output: "", Error: ""), actual: result);
    }

    [Fact]
    public async Task AnUnparseableFeedExitsThreeAndSaysWhyAsync()
    {
        Result result = await RunAsync(
            urls: new("[]"),
            args: ["discovery", "priorities", "--url", FEED, "--user", "me"],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: ExitCodes.Unparseable, actual: result.ExitCode);
        Assert.Equal(expected: string.Empty, actual: result.Output);
        Assert.StartsWith(
            expectedStartString: $"credfeto-orchestrator: the priorities feed at {FEED}?user=me is not the expected "
                + "JSON: ",
            actualString: result.Error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnUnreachableFeedExitsOneAndSaysHowOftenItWasTriedAsync()
    {
        Result result = await RunAsync(
            urls: new(null, null),
            args: ["discovery", "priorities", "--url", FEED, "--attempts", "2", "--delay-secs", "0"],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: new(
                ExitCode: ExitCodes.Failure,
                Output: "",
                Error: $"credfeto-orchestrator: the priorities feed at {FEED} could not be read after 2 attempt(s): "
                    + $"{FEED} could not be read: refused\n"
            ),
            actual: result
        );
    }

    [Fact]
    public async Task TheWorkQueueIsTheOwnersListItsFieldsAndGatesAsync()
    {
        Result result = await RunAsync(
            urls: new(
                """{"priorities":[{"id":1,"itemType":"Issue","repository":"o/r","priority":2,"status":"Open","isOnHold":false},"""
                    + """{"id":2,"itemType":"Issue","repository":"x/r","priority":1,"status":"Open","isOnHold":false},"""
                    + """{"id":"3","itemType":"Task","repository":"o/s","priority":1,"status":"Draft","isOnHold":false}]}"""
            ),
            args: ["discovery", "work-queue", "--url", FEED, "--user", "me", "--owner", "o", "--skip-repos", "o/s bad"],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: new(
                ExitCode: 0,
                Output: "ok\02\0"
                    + """[{"id":1,"itemType":"Issue","repository":"o/r","priority":2,"status":"Open","isOnHold":false},"""
                    + """{"id":"3","itemType":"Task","repository":"o/s","priority":1,"status":"Draft","isOnHold":false}]"""
                    + "\01\0bad\01\0Issue\0o/r\02\03\0Task\0o/s\01\0ok\0bad-type\0",
                Error: ""
            ),
            actual: result
        );
    }

    [Fact]
    public async Task AnEmptyWorkQueueStopsAfterTheIgnoredEntryCountAsync()
    {
        Result result = await RunAsync(
            urls: new("""{"priorities":[{"id":2,"repository":"x/r","status":"Open","isOnHold":false}]}"""),
            args: ["discovery", "work-queue", "--url", FEED, "--owner", "o", "--skip-repos", "bad"],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: new(ExitCode: 0, Output: "ok\00\0[]\00\0", Error: ""), actual: result);
    }

    [Fact]
    public async Task AWorkQueueFeedThatCannotBeReadIsAnAnswerAndTheProblemIsReportedAsync()
    {
        Result unreachable = await RunAsync(
            urls: new(null, null),
            args: ["discovery", "work-queue", "--url", FEED, "--user", "a b", "--attempts", "2", "--delay-secs", "0"],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );
        Result unparseable = await RunAsync(
            urls: new("[]"),
            args: ["discovery", "work-queue", "--url", FEED],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: unreachable.ExitCode);
        Assert.Equal(expected: $"unreachable\0{FEED}?user=a%20b\0", actual: unreachable.Output);
        Assert.StartsWith(
            expectedStartString: $"credfeto-orchestrator: the priorities feed at {FEED}?user=a%20b could not be read "
                + "after 2 attempt(s): ",
            actualString: unreachable.Error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: 0, actual: unparseable.ExitCode);
        Assert.Equal(expected: $"unparseable\0{FEED}\0", actual: unparseable.Output);
        Assert.StartsWith(
            expectedStartString: $"credfeto-orchestrator: the priorities feed at {FEED} is not the expected JSON: ",
            actualString: unparseable.Error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AWorkListMainCannotFilterExitsThreeAndSaysWhyAsync()
    {
        Result result = await RunAsync(
            urls: new("""{"priorities":[{"id":1,"repository":5,"status":"Open","isOnHold":false}]}"""),
            args: ["discovery", "work-queue", "--url", FEED, "--owner", "o"],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: ExitCodes.Unparseable, actual: result.ExitCode);
        Assert.Equal(expected: string.Empty, actual: result.Output);
        Assert.StartsWith(
            expectedStartString: "credfeto-orchestrator: cannot filter and count the work list: ",
            actualString: result.Error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TrustedLoginsArePrintedWithoutANewlineAsync()
    {
        Result result = await RunAsync(
            urls: new(),
            args: ["discovery", "trusted-logins", "--repo", "org/repo", "--creator", "github-advanced-security[bot]"],
            mcp: new(failures: 0, result: """{"collaborators":[]}"""),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: new(ExitCode: 0, Output: "[\n  \"copilot-pull-request-reviewer\"\n]", Error: ""),
            actual: result
        );
    }

    [Fact]
    public async Task CollaboratorsThatCannotBeReadExitOneAndSayWhyAsync()
    {
        Result result = await RunAsync(
            urls: new(),
            args: ["discovery", "trusted-logins", "--repo", "org/repo", "--attempts", "1"],
            mcp: new(failures: 1, result: """{"collaborators":[]}"""),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: new(
                ExitCode: ExitCodes.Failure,
                Output: "",
                Error: "credfeto-orchestrator: the collaborators of org/repo could not be read after 1 attempt(s): "
                    + "the server is down\n"
            ),
            actual: result
        );
    }

    [Theory]
    [InlineData(
        """{"incidents":[{"name":"Down","impact":"major","created_at":"t","components":[{"name":"Issues"}]}]}""",
        0,
        "Down\tt\n"
    )]
    [InlineData(
        """{"incidents":[{"name":"Slow","impact":"minor","created_at":"t","components":[{"name":"Issues"}]}]}""",
        3,
        "Slow\tt\tIssues: unknown\n"
    )]
    [InlineData("""{"incidents":[]}""", 4, "")]
    public async Task TheGitHubIncidentIsPrintedWithItsExitCodeAsync(string status, int exitCode, string output)
    {
        Result result = await RunAsync(
            urls: new(status),
            args: ["discovery", "github-incident", "--url", STATUS],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: new(ExitCode: exitCode, Output: output, Error: ""), actual: result);
    }

    [Fact]
    public async Task AStatusThatCannotBeReadExitsOneAndSaysWhyAsync()
    {
        Result result = await RunAsync(
            urls: new(),
            args: ["discovery", "github-incident", "--url", STATUS],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: new(
                ExitCode: ExitCodes.Failure,
                Output: "",
                Error: $"credfeto-orchestrator: {STATUS} could not be read: refused\n"
            ),
            actual: result
        );
    }

    [Theory]
    [InlineData(
        """{"incidents":[{"name":"Down","impact":"major","created_at":"t","components":[{"name":"Issues"}]}]}""",
        "skip GitHub incident open (Down, since t) \u2014 skipping work this tick\n"
    )]
    [InlineData(
        """{"incidents":[{"name":"Slow","impact":"minor","created_at":"t","components":[{"name":"Issues"}]}]}""",
        "warn GitHub incident open (Slow, since t, Issues: unknown) \u2014 minor, continuing\n"
    )]
    [InlineData(
        """{"components":[{"name":"Issues","status":"partial_outage"}],"incidents":[{"name":"Slow","impact":"minor","cre"""
            + """ated_at":"t","components":[{"name":"Issues"}]}]}""",
        "skip GitHub incident open (Slow, since t) \u2014 skipping work this tick\n"
    )]
    [InlineData(
        """{"incidents":[{"name":"A\tB","impact":"minor","created_at":"1\n2","components":[{"name":"Issues"}]}]}""",
        "warn GitHub incident open (A B, since 1 2, Issues: unknown) \u2014 minor, continuing\n"
    )]
    [InlineData(
        """{"incidents":[{"name":"Copilot is slow","impact":"major","created_at":"t","comp"""
            + """onents":[{"name":"Copilot"}]}]}""",
        ""
    )]
    [InlineData("""{"incidents":[]}""", "")]
    public async Task TheGitHubGatePrintsMainsDecisionAsync(string status, string output)
    {
        Result result = await RunAsync(
            urls: new(status),
            args: ["discovery", "github-gate", "--url", STATUS],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: new(ExitCode: ExitCodes.Success, Output: output, Error: ""), actual: result);
    }

    [Theory]
    [InlineData(null, "credfeto-orchestrator: " + STATUS + " could not be read: refused\n")]
    [InlineData("not json", "credfeto-orchestrator: the status is not the expected JSON: ")]
    [InlineData("""{"incidents":{}}""", "credfeto-orchestrator: the status is not the expected JSON: ")]
    public async Task AStatusThatCannotBeReadIsAWarningAndTheProblemIsReportedAsync(string? status, string error)
    {
        Result result = await RunAsync(
            urls: status is null ? new() : new(status),
            args: ["discovery", "github-gate", "--url", STATUS],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: ExitCodes.Success, actual: result.ExitCode);
        Assert.Equal(
            expected: "warn Could not read GitHub status from "
                + STATUS
                + " \u2014 carrying on as if GitHub is healthy\n",
            actual: result.Output
        );
        Assert.StartsWith(
            expectedStartString: error,
            actualString: result.Error,
            comparisonType: StringComparison.Ordinal
        );
    }

    // github_incident_open could not use these URLs either, so main warned that the status could not be read
    [Theory]
    [InlineData("summary.json")]
    [InlineData("")]
    public async Task AUrlTheGateCannotReadIsAWarningAsync(string url)
    {
        FakeUrlReader urls = new("""{"incidents":[]}""");
        Result result = await RunAsync(
            urls: urls,
            args: ["discovery", "github-gate", "--url", url],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: new(
                ExitCode: ExitCodes.Success,
                Output: "warn Could not read GitHub status from "
                    + url
                    + " \u2014 carrying on as if GitHub is healthy\n",
                Error: "credfeto-orchestrator: --url must be an absolute URL\n"
            ),
            actual: result
        );
        Assert.Empty(urls.Requests);
    }

    [Theory]
    [InlineData("https://status.example/\uFFFD")]
    [InlineData("https://status.example/a\nb")]
    public async Task AUrlMainCouldNotNameIsRefusedAsync(string url)
    {
        FakeUrlReader urls = new("""{"incidents":[]}""");
        Result result = await RunAsync(
            urls: urls,
            args: ["discovery", "github-gate", "--url", url],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: new(
                ExitCode: ExitCodes.Refused,
                Output: "",
                Error: "credfeto-orchestrator: refusing the status URL, which is not UTF-8 or holds a line break\n"
            ),
            actual: result
        );
        Assert.Empty(urls.Requests);
    }

    [Fact]
    public async Task AnInvalidDiscoveryCommandIsAUsageErrorAsync()
    {
        Result result = await RunAsync(
            urls: new(),
            args: ["discovery", "priorities"],
            mcp: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: ExitCodes.Usage, actual: result.ExitCode);
        Assert.StartsWith(
            expectedStartString: "credfeto-orchestrator: --url is required\n",
            actualString: result.Error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ACancelledDiscoveryCommandExitsWithTheSignalCodeAsync()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        Result result = await RunAsync(
            urls: new(),
            args: ["discovery", "trusted-logins", "--repo", "org/repo"],
            mcp: new(failures: 0, result: """{"collaborators":[]}"""),
            cancellationToken: cancelled.Token
        );

        Assert.Equal(expected: ExitCodes.Cancelled, actual: result.ExitCode);
    }

    private static async Task<Result> RunAsync(
        FakeUrlReader urls,
        string[] args,
        ScriptedMcpToolCaller? mcp,
        CancellationToken cancellationToken
    )
    {
        GitHubReader github = new(mcp ?? new(failures: int.MaxValue, result: string.Empty));
        CommandRunner runner = new(
            fingerprints: new FingerprintCalculator(),
            files: new FakeFileContentReader(),
            github: github,
            discovery: DiscoveryFakes.Runner(urls: urls, delay: new(), github: github)
        );
        using MemoryStream stdin = new();
        await using StringWriter output = new();
        await using StringWriter error = new();

        int exitCode = await runner.RunAsync(
            args: args,
            input: stdin,
            output: output,
            error: error,
            cancellationToken: cancellationToken
        );

        return new(ExitCode: exitCode, Output: output.ToString(), Error: error.ToString());
    }
}
