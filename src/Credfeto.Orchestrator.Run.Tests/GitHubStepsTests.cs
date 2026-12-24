using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The GitHub steps after the run lock (slice 115 of ~122): github_health_gate, accept_owner_repo_invitations and
// resolve_gh_me with main's warning, as lib/github-health, lib/github and oneshot's main run them
public sealed class GitHubStepsTests : TestBase
{
    private const string GATE = "discovery github-gate";

    private const string INVITATIONS = "github repo-invitations";

    private const string WHOAMI = "github whoami";

    private const string NOT_APPLIED =
        "die Could not check GitHub's status: /t/tool discovery github-gate printed a line oneshot does not apply";

    private const string GATE_CALL =
        "tool discovery github-gate --url https://status/summary.json --component Git Operations --component Issues"
        + " --serious-impact major --outage-status major_outage";

    [Fact]
    public async Task NoIncidentCarriesOnToTheInvitationsAndTheLoginAsync()
    {
        FakeStartUpTools tools = new();

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Null(outcome.StopStatus);
        Assert.Equal(expected: "steward", actual: Encoding.UTF8.GetString(outcome.Login.Span));
        Assert.Equal(
            expected: [GATE_CALL, "tool github repo-invitations --owner acme", "tool github whoami"],
            actual: tools.Calls
        );
        Assert.Empty(log.Lines);
    }

    [Theory]
    [InlineData("skip GitHub is down\n", 0, "warn GitHub is down")]
    [InlineData("skip \n", 0, "warn ")]
    [InlineData("skip x\n\n\n", 0, "warn x")]
    [InlineData("skip\n", 1, NOT_APPLIED)]
    [InlineData("skip a\nskip b\n", 1, NOT_APPLIED)]
    [InlineData("Skip a\n", 1, NOT_APPLIED)]
    [InlineData(" skip a", 1, NOT_APPLIED)]
    [InlineData("warn\n", 1, NOT_APPLIED)]
    public async Task TheGateStopsTheRunAsBashDidAsync(string answer, int status, string line)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: GATE, status: 0, output: answer);

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Equal(expected: status, actual: outcome.StopStatus);
        Assert.Equal(expected: [GATE_CALL], actual: tools.Calls);
        Assert.Equal(expected: [line], actual: log.Lines);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(127)]
    public async Task AGateThatGivesNoAnswerDiesAsync(int status)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: GATE, status: status, output: "skip x\n");

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Equal(expected: 1, actual: outcome.StopStatus);
        Assert.Equal(
            expected: ["die Could not check GitHub's status: /t/tool discovery github-gate gave no answer"],
            actual: log.Lines
        );
    }

    [Theory]
    [InlineData("warn GitHub is slow\n", "warn GitHub is slow")]
    [InlineData("warn \n", "warn ")]
    [InlineData("warn a\0b\n", "warn ab")]
    public async Task AWarningCarriesOnAsync(string answer, string line)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: GATE, status: 0, output: answer);

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Null(outcome.StopStatus);
        Assert.Equal(expected: [line], actual: log.Lines);
        Assert.Equal(expected: 3, actual: tools.Calls.Count);
    }

    [Theory]
    [InlineData("\n\n")]
    [InlineData("\0")]
    [InlineData("")]
    public async Task AnEmptyAnswerCarriesOnQuietlyAsync(string answer)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: GATE, status: 0, output: answer);

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Null(outcome.StopStatus);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task WithoutAnOwnerNoInvitationsAreReadAsync()
    {
        FakeStartUpTools tools = new();

        (_, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values(owner: string.Empty));

        Assert.Equal(expected: [GATE_CALL, "tool github whoami"], actual: tools.Calls);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task InvitationsThatCannotBeReadAreWarnedAboutAsync()
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: INVITATIONS, status: 1, output: "1\tacme/a\tfalse\n");

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Null(outcome.StopStatus);
        Assert.Equal(
            expected: ["warn Could not read the repository invitations for acme - trying again next tick"],
            actual: log.Lines
        );
        Assert.Equal(expected: "tool github whoami", actual: tools.Calls[^1]);
    }

    [Fact]
    public async Task EachPendingInvitationIsAcceptedAsync()
    {
        FakeStartUpTools tools = new();
        tools.CommandStatuses["gh"] = 0;
        Answer(tools: tools, key: INVITATIONS, status: 0, output: "11\tacme/a\tfalse\n12\tacme/b.c_d-e\tno\n");

        (_, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Equal(
            expected:
            [
                GATE_CALL,
                "tool github repo-invitations --owner acme",
                "gh api -X PATCH user/repository_invitations/11 >null <here",
                "gh api -X PATCH user/repository_invitations/12 >null <here",
                "tool github whoami",
            ],
            actual: tools.Calls
        );
        Assert.Equal(
            expected: ["info ✓ Accepted the invitation to acme/a", "info ✓ Accepted the invitation to acme/b.c_d-e"],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task AnInvitationThatCannotBeAcceptedIsWarnedAboutAsync()
    {
        FakeStartUpTools tools = new();
        tools.CommandStatuses["gh"] = 1;
        Answer(tools: tools, key: INVITATIONS, status: 0, output: "11\tacme/a\tfalse");

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Null(outcome.StopStatus);
        Assert.Equal(
            expected: ["warn Could not accept the invitation to acme/a - trying again next tick"],
            actual: log.Lines
        );
    }

    [Theory]
    [InlineData("x1\tacme/a\tfalse")]
    [InlineData("1x\tacme/a\tfalse")]
    [InlineData("-1\tacme/a\tfalse")]
    [InlineData("1\tacme\tfalse")]
    [InlineData("1\tacme/a/b\tfalse")]
    [InlineData("1\tac me/a\tfalse")]
    [InlineData("1\tacme_x/a\tfalse")]
    [InlineData("1\t/a\tfalse")]
    [InlineData("1\tacme/\tfalse")]
    [InlineData("1 acme/a false")]
    [InlineData("")]
    [InlineData("\t\t\t")]
    public async Task ALineBashsTestsRefuseIsSkippedAsync(string answer)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: INVITATIONS, status: 0, output: answer);

        (_, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Equal(
            expected: [GATE_CALL, "tool github repo-invitations --owner acme", "tool github whoami"],
            actual: tools.Calls
        );
        Assert.Empty(log.Lines);
    }

    [Theory]
    [InlineData("\t\t7\t\tacme/a\t\tfalse\t\t", "7")]
    [InlineData("7\tacme/a", "7")]
    [InlineData("7\tacme/a\tfalse\textra", "7")]
    public async Task TabsSplitTheFieldsAsReadDoesAsync(string answer, string id)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: INVITATIONS, status: 0, output: answer);

        _ = await this.RunAsync(tools: tools, values: Values());

        string accept = "gh api -X PATCH user/repository_invitations/" + id + " >null <here";
        Assert.Contains(collection: tools.Calls, filter: call => StringComparer.Ordinal.Equals(x: call, y: accept));
    }

    [Fact]
    public async Task AnExpiredInvitationIsWarnedAboutOnceWithAMarkerAsync()
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: INVITATIONS, status: 0, output: "7\tacme/a\ttrue\n8\tacme/b\ttrue\t\n");
        tools.Files["/state/repo-invitations/acme/8.expired-warned"] = [];

        (_, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Equal(
            expected:
            [
                GATE_CALL,
                "tool github repo-invitations --owner acme",
                "mkdir -p /state/repo-invitations/acme 2>null <here",
                "touch /state/repo-invitations/acme/7.expired-warned 2>null <here",
                "tool github whoami",
            ],
            actual: tools.Calls
        );
        Assert.Equal(
            expected:
            [
                "warn The invitation to acme/a has expired and cannot be accepted - ask the owner to send a new one",
            ],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task AMarkerDirectoryThatCannotBeMadeIsNotTouchedAsync()
    {
        FakeStartUpTools tools = new();
        tools.CommandStatuses["mkdir"] = 1;
        Answer(tools: tools, key: INVITATIONS, status: 0, output: "7\tacme/a\ttrue");

        _ = await this.RunAsync(tools: tools, values: Values());

        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith(value: "touch", comparisonType: StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("", "\n")]
    [InlineData("11\tacme/a\tfalse\n\n", "11\tacme/a\tfalse\n")]
    [InlineData("11\tacme/a\tfalse", "11\tacme/a\tfalse\n")]
    public async Task TheInvitationsAreReadFromAHereStringThatIsClosedAfterAsync(string answer, string hereString)
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: INVITATIONS, status: 0, output: answer);

        _ = await this.RunAsync(tools: tools, values: Values());

        Assert.Equal(expected: [hereString], actual: tools.HereStrings);
        Assert.Equal(expected: 0, actual: tools.OpenHereStringsLeft);
    }

    [Fact]
    public async Task NoLoopRunsWhenTheHereStringCannotBeMadeAsync()
    {
        FakeStartUpTools tools = new() { HereStringFails = true };
        Answer(tools: tools, key: INVITATIONS, status: 0, output: "11\tacme/a\tfalse\n");

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.Null(outcome.StopStatus);
        Assert.Equal(
            expected: [GATE_CALL, "tool github repo-invitations --owner acme", "tool github whoami"],
            actual: tools.Calls
        );
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task AGivenLoginIsKeptWithoutAskingAsync()
    {
        FakeStartUpTools tools = new();
        tools.Variables["_GH_ME"] = "given";

        (GitHubOutcome outcome, _) = await this.RunAsync(tools: tools, values: Values(owner: string.Empty));

        Assert.Equal(expected: "given", actual: Encoding.UTF8.GetString(outcome.Login.Span));
        Assert.Equal(expected: [GATE_CALL], actual: tools.Calls);
    }

    [Fact]
    public async Task AnEmptyGivenLoginIsLookedUpAsync()
    {
        FakeStartUpTools tools = new();
        tools.Variables["_GH_ME"] = string.Empty;

        (GitHubOutcome outcome, _) = await this.RunAsync(tools: tools, values: Values(owner: string.Empty));

        Assert.Equal(expected: "steward", actual: Encoding.UTF8.GetString(outcome.Login.Span));
    }

    [Fact]
    public async Task TheLoginIsRetriedWithASleepBetweenTriesAsync()
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: WHOAMI, status: 1, output: "x\n");
        tools.ToolAnswers[WHOAMI].Enqueue(FakeStartUpTools.Answer(status: 0, output: "\n"));
        tools.ToolAnswers[WHOAMI].Enqueue(FakeStartUpTools.Answer(status: 0, output: "me\n\n"));

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            values: Values(owner: string.Empty) with
            {
                LoginAttempts = "3",
                LoginDelay = "007",
            }
        );

        Assert.Equal(expected: "me", actual: Encoding.UTF8.GetString(outcome.Login.Span));
        Assert.Equal(
            expected:
            [
                GATE_CALL,
                "tool github whoami",
                "sleep 007",
                "tool github whoami",
                "sleep 007",
                "tool github whoami",
            ],
            actual: tools.Calls
        );
        Assert.Empty(log.Lines);
    }

    [Theory]
    [InlineData("1", "0", 1, 0)]
    [InlineData("2", "0", 2, 0)]
    [InlineData("3", "1", 3, 2)]
    [InlineData("03", "1", 3, 2)]
    public async Task ALoginThatCannotBeFoundIsWarnedAboutTwiceAsync(
        string attempts,
        string delay,
        int tries,
        int sleeps
    )
    {
        FakeStartUpTools tools = new();
        Answer(tools: tools, key: WHOAMI, status: 0, output: string.Empty);

        (GitHubOutcome outcome, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            values: Values(owner: string.Empty) with
            {
                LoginAttempts = attempts,
                LoginDelay = delay,
            }
        );

        Assert.Null(outcome.StopStatus);
        Assert.True(condition: outcome.Login.IsEmpty, userMessage: "no login");
        Assert.Equal(expected: tries, actual: Count(calls: tools.Calls, call: "tool github whoami"));
        Assert.Equal(expected: sleeps, actual: Count(calls: tools.Calls, call: "sleep 1"));
        Assert.Equal(
            expected:
            [
                "warn Failed to determine current GitHub user after " + attempts + " attempt(s)",
                "warn Fetching priorities without the user parameter",
            ],
            actual: log.Lines
        );
    }

    [Theory]
    [InlineData("\t\t7\t\tacme/a\t\tfalse\t\t", "7", "acme/a", "false")]
    [InlineData("7", "7", "", "")]
    [InlineData("", "", "", "")]
    [InlineData("7\t\t", "7", "", "")]
    [InlineData("7\ta\tb\t\tc\t", "7", "a", "b\t\tc")]
    [InlineData("7 8\ta b\tc d", "7 8", "a b", "c d")]
    public static void InvitationFieldsSplitAsReadSplits(string line, string id, string repository, string expired)
    {
        InvitationFields fields = InvitationFields.Read(Encoding.UTF8.GetBytes(line));

        Assert.Equal(expected: id, actual: Encoding.UTF8.GetString(fields.Id.Span));
        Assert.Equal(expected: repository, actual: Encoding.UTF8.GetString(fields.Repository.Span));
        Assert.Equal(expected: expired, actual: Encoding.UTF8.GetString(fields.Expired.Span));
    }

    private static int Count(List<string> calls, string call)
    {
        return calls.FindAll(c => StringComparer.Ordinal.Equals(x: c, y: call)).Count;
    }

    private static void Answer(FakeStartUpTools tools, string key, int status, string output)
    {
        tools.ToolAnswers[key] = new Queue<ToolAnswer>([FakeStartUpTools.Answer(status: status, output: output)]);
    }

    private static StartUpValues Values(string owner = "acme")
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
            Components = ["Git Operations"u8.ToArray(), "Issues"u8.ToArray()],
            SeriousImpacts = ["major"u8.ToArray()],
            OutageStatuses = ["major_outage"u8.ToArray()],
            LoginAttempts = "3",
            LoginDelay = "0",
        };
    }

    private async Task<(GitHubOutcome Outcome, FakeBashLog Log)> RunAsync(FakeStartUpTools tools, StartUpValues values)
    {
        FakeBashLog log = new();
        GitHubOutcome outcome = await new GitHubSteps(tools: tools, log: log).RunAsync(
            values: values,
            settings: EnvSettings.None,
            cancellationToken: this.CancellationToken()
        );

        return (outcome, log);
    }
}
