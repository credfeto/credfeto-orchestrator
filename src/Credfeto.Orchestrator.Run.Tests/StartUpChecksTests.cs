using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class StartUpChecksTests : TestBase
{
    private const string COMMAND = "/s/bin/current/Credfeto.Orchestrator.Cmd";

    private const string ENV_FILE = "/c/orchestrator/.env";

    private const string ONESHOT_DIR = "/o";

    private const string STOP_FAILED_3 = " agent stop-ssh-agent failed (exit 3); leaving the agent running";

    private const string STOP_FAILED_2 = " agent stop-ssh-agent failed (exit 2); leaving the agent running";

    private const string NO_ANSWER =
        "die Could not check the required tools: " + COMMAND + " config required-tools gave no answer";

    private const string NOT_APPLIED =
        "die Could not check the required tools: "
        + COMMAND
        + " config required-tools printed a line oneshot does not apply";

    [Fact]
    public async Task TheChecksAskInMainsOrderAndPrintTheVersionAsync()
    {
        FakeStartUpTools tools = new();
        tools.Git[ONESHOT_DIR] = FakeStartUpTools.Answer(status: 0, output: "abc1234\n");

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values(path: "/p", home: "/h"));

        Assert.True(condition: carryOn, userMessage: "the checks carry on");
        Assert.Equal(
            expected:
            [
                "config required-tools --path /p --home /h",
                "config env",
                "git /o rev-parse --short HEAD",
                "config validate --config-dir /c --uid 1000 --missing GIT_USER_NAME --missing GIT_USER_EMAIL"
                    + " --missing GIT_SIGNING_KEY",
                "config disk-space --work /w --home /h",
                "mkdir -p /state/locks",
                "open /state/locks/_global.lock at 9",
                "flock 9",
                "tool discovery github-gate --url ",
                "tool github whoami",
                "$(mktemp)",
                "tool discovery work-queue --url  --user steward --skip-repos  --attempts 3 --delay-secs 2 >/tmp/tmp.q",
                "hand-back /tmp/tmp.q",
                "rm -f /tmp/tmp.q",
                "keep 10",
            ],
            actual: tools.Calls
        );
        Assert.Equal(
            expected: ["info oneshot version: abc1234", "info Fetching priorities from ..."],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task TheCgroupParentIsAssignedForTheCommandsAfterTheLeafAsync()
    {
        FakeStartUpTools tools = new();
        tools.Git[ONESHOT_DIR] = FakeStartUpTools.Answer(status: 0, output: "abc1234\n");
        tools.Readable["/proc/self/cgroup"] = "0::/system.slice/o.service/0\n"u8.ToArray();

        (bool carryOn, _) = await this.RunAsync(tools: tools, values: Values());

        Assert.True(condition: carryOn, userMessage: "the checks carry on");
        Assert.Equal(
            expected: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["PODMAN_CGROUP_PARENT"] = "/system.slice/o.service",
                ["_GH_ME"] = "steward",
            },
            actual: tools.Assigned
        );
    }

    [Fact]
    public async Task PathAndHomeArePassedOnlyWhenBashHadThemAsync()
    {
        FakeStartUpTools tools = new();

        (bool carryOn, _) = await this.RunAsync(tools: tools, values: Values());

        Assert.True(condition: carryOn, userMessage: "the checks carry on");
        Assert.Equal(expected: "config required-tools", actual: tools.Calls[0]);
    }

    [Theory]
    [InlineData(3, "", NO_ANSWER)]
    [InlineData(1, "missing curl\n", NO_ANSWER)]
    [InlineData(0, "missing curl\n", "die Required tool not found: curl")]
    [InlineData(0, "missing curl\n\n\n", "die Required tool not found: curl")]
    [InlineData(0, "missing c\0url", "die Required tool not found: curl")]
    [InlineData(0, "missing sha256sum or shasum\n", "die Required tool not found: sha256sum or shasum")]
    [InlineData(0, "missing timeout", "die Required tool not found: timeout")]
    [InlineData(0, "missing bash\n", NOT_APPLIED)]
    [InlineData(0, " missing curl", NOT_APPLIED)]
    [InlineData(0, "missing curl\nmissing jq\n", NOT_APPLIED)]
    public async Task ARequiredToolsAnswerThatStopsTheRunDiesAsBashDidAsync(int status, string output, string line)
    {
        FakeStartUpTools tools = new() { RequiredTools = FakeStartUpTools.Answer(status: status, output: output) };

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.False(condition: carryOn, userMessage: "the checks stop the run");
        Assert.Equal(expected: [line], actual: log.Lines);
        Assert.Equal(expected: ["config required-tools"], actual: tools.Calls);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    [InlineData(130)]
    public async Task AnEnvThatGivesNoAnswerDiesAsync(int status)
    {
        FakeStartUpTools tools = new()
        {
            Env = FakeStartUpTools.Answer(status: status, output: "set GIT_USER_NAME=x\n"),
        };

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.False(condition: carryOn, userMessage: "the checks stop the run");
        Assert.Equal(
            expected: ["die Could not read " + ENV_FILE + ": " + COMMAND + " config env gave no answer"],
            actual: log.Lines
        );
        Assert.Equal(expected: ["config required-tools", "config env"], actual: tools.Calls);
    }

    [Fact]
    public async Task TheEnvWarningsArePrintedInOrderAsync()
    {
        FakeStartUpTools tools = new()
        {
            Env = FakeStartUpTools.Answer(
                status: 0,
                output: "set GIT_USER_NAME=a b\nwarn first\nset KB_MCP_TOKEN=\nwarn  second \n"
                    + "export GH_HOST=github.com\n"
            ),
        };
        tools.Git[ONESHOT_DIR] = FakeStartUpTools.Answer(status: 0, output: "abc\n");

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.True(condition: carryOn, userMessage: "the checks carry on");
        Assert.Equal(
            expected: ["warn first", "warn  second ", "info oneshot version: abc", "info Fetching priorities from ..."],
            actual: log.Lines
        );
    }

    [Theory]
    [InlineData("set NOT_A_SETTING=x")]
    [InlineData("set GIT_USER_NAME")]
    [InlineData("export GIT_USER_NAME=x")]
    [InlineData("export GH_HOST")]
    [InlineData("warn")]
    [InlineData("set  GIT_USER_NAME=x")]
    [InlineData("Set GIT_USER_NAME=x")]
    [InlineData("set GIT_USER_NAME=x\n\nset GIT_USER_EMAIL=y")]
    [InlineData("anything")]
    public async Task AnEnvLineOneshotDoesNotApplyDiesAfterTheWarningsBeforeItAsync(string lines)
    {
        FakeStartUpTools tools = new()
        {
            Env = FakeStartUpTools.Answer(status: 0, output: "warn before\n" + lines + "\nwarn after\n"),
        };

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.False(condition: carryOn, userMessage: "the checks stop the run");
        Assert.Equal(
            expected:
            [
                "warn before",
                "die Could not read " + ENV_FILE + ": " + COMMAND + " config env printed a line oneshot does not apply",
            ],
            actual: log.Lines
        );
    }

    [Theory]
    [InlineData("set GIT_USER_NAME=")]
    [InlineData("set GIT_USER_NAME==x=")]
    [InlineData("set ORCHESTRATOR_SKIP_REPOS=a/b c/d")]
    [InlineData("export GH_TOKEN=t")]
    [InlineData("export GH_ENTERPRISE_TOKEN=")]
    [InlineData("warn ")]
    public async Task AnEnvLineOneshotAppliesCarriesOnAsync(string line)
    {
        FakeStartUpTools tools = new() { Env = FakeStartUpTools.Answer(status: 0, output: line + "\n") };

        (bool carryOn, _) = await this.RunAsync(tools: tools, values: Values());

        Assert.True(condition: carryOn, userMessage: "the checks carry on");
    }

    [Theory]
    [InlineData(128, "", "unknown")]
    [InlineData(127, "", "unknown")]
    [InlineData(1, "abc\n", "abc\nunknown")]
    [InlineData(0, "abc\n\n", "abc")]
    [InlineData(0, "", "")]
    [InlineData(0, "a\0bc\n", "abc")]
    public async Task TheVersionIsWhatBashsCommandSubstitutionMadeOfGitAsync(int status, string output, string version)
    {
        FakeStartUpTools tools = new();
        tools.Git[ONESHOT_DIR] = FakeStartUpTools.Answer(status: status, output: output);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values());

        Assert.True(condition: carryOn, userMessage: "the checks carry on");
        Assert.Equal(
            expected: ["info oneshot version: " + version, "info Fetching priorities from ..."],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task APinnedRunNamesTheCheckoutAsync()
    {
        FakeStartUpTools tools = new();
        tools.Git[ONESHOT_DIR] = FakeStartUpTools.Answer(status: 0, output: "aaa\n");
        tools.Git["/checkout"] = FakeStartUpTools.Answer(status: 0, output: "bbb\n");

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, values: Values(checkout: "/checkout"));

        Assert.True(condition: carryOn, userMessage: "the checks carry on");
        Assert.Equal(
            expected:
            [
                "info oneshot version: aaa (pinned to the installed tool's commit; the checkout /checkout is at bbb)",
                "info Fetching priorities from ...",
            ],
            actual: log.Lines
        );
        Assert.Equal(
            expected: ["git /o rev-parse --short HEAD", "git /checkout rev-parse --short HEAD"],
            actual: tools.Calls[2..4]
        );
    }

    [Fact]
    public async Task MessagesCarryTheBytesBashGaveAsync()
    {
        FakeStartUpTools tools = new() { RequiredTools = FakeStartUpTools.Answer(status: 3, output: "") };
        StartUpValues values = Values() with { Command = new byte[] { 0x2f, 0xff, 0x74 } };

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, values: values);

        Assert.False(condition: carryOn, userMessage: "the checks stop the run");
        Assert.Equal(
            expected:
            [
                "die hex:"
                    + Convert.ToHexStringLower([
                        .. "Could not check the required tools: "u8,
                        0x2f,
                        0xff,
                        0x74,
                        .. " config required-tools gave no answer"u8,
                    ]),
            ],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task NoSocketStopsNothingAsync()
    {
        FakeStartUpTools tools = new();
        FakeBashLog log = new();

        await new StartUpChecks(tools: tools, log: log).StopSshAgentAsync(
            values: Values(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Empty(tools.Calls);
        Assert.Empty(log.Lines);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(3, "warn " + COMMAND + STOP_FAILED_3)]
    [InlineData(2, "warn " + COMMAND + STOP_FAILED_2)]
    public async Task TheAgentIsStoppedAsTheExitTrapStoppedItAsync(int status, string line)
    {
        FakeStartUpTools tools = new() { StopStatus = status };
        FakeBashLog log = new();

        await new StartUpChecks(tools: tools, log: log).StopSshAgentAsync(
            values: Values() with
            {
                SshAuthSock = "/run/agent.sock",
                User = "me",
            },
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: ["stop /run/agent.sock me"], actual: tools.Calls);
        Assert.Equal(expected: line.Length == 0 ? [] : [line], actual: log.Lines);
    }

    private static StartUpValues Values(string? path = null, string? home = null, string checkout = ONESHOT_DIR)
    {
        return new(
            Command: Encoding.UTF8.GetBytes(COMMAND),
            EnvFile: Encoding.UTF8.GetBytes(ENV_FILE),
            OneshotDirectory: ONESHOT_DIR,
            CheckoutDirectory: checkout,
            OneshotDirectoryBytes: Encoding.UTF8.GetBytes(ONESHOT_DIR),
            CheckoutDirectoryBytes: Encoding.UTF8.GetBytes(checkout),
            User: "me",
            StateDirectory: "/state",
            Owner: string.Empty,
            Path: path,
            Home: home,
            SshAuthSock: null,
            ConfigDirectory: "/c",
            ConfigDirectoryBytes: Encoding.UTF8.GetBytes("/c"),
            SshAuthSockBytes: null,
            BlockedSignals: 0,
            Work: "/w",
            RetentionDays: "30"
        );
    }

    private async Task<(bool CarryOn, FakeBashLog Log)> RunAsync(FakeStartUpTools tools, StartUpValues values)
    {
        FakeBashLog log = new();
        StartUpOutcome outcome = await new StartUpChecks(tools: tools, log: log).RunAsync(
            values: values,
            cancellationToken: this.CancellationToken()
        );

        return (outcome.StopStatus is null, log);
    }
}
