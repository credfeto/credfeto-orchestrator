using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class HostChecksTests : TestBase
{
    private const string COMMAND = "/s/bin/current/Credfeto.Orchestrator.Cmd";

    private const string SOCKET = "/run/agent.sock";

    private const string VALIDATE = "config validate --config-dir /c --uid 1000";

    private const string NO_KEY_SETTINGS =
        " --missing GIT_USER_NAME --missing GIT_USER_EMAIL --missing GIT_SIGNING_KEY";

    private const string KEY = "998C8650E8F40244";

    private const string GPG = "gpg --batch --no-tty --list-secret-keys " + KEY + " >null";

    private const string DOWN_STATE = "/state/.host_health_ssh_agent_down__global.state";

    private static readonly EnvExport[] Signed =
    [
        new(Name: "GIT_USER_NAME", Value: "Bot"u8.ToArray()),
        new(Name: "GIT_USER_EMAIL", Value: "bot@example.invalid"u8.ToArray()),
        new(Name: "GIT_SIGNING_KEY", Value: Encoding.ASCII.GetBytes(KEY)),
    ];

    [Fact]
    public async Task ValidationIsAskedWithTheMissingSettingsAndTheOwnerAsync()
    {
        FakeStartUpTools tools = new();

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, settings: Settings(), owner: "acme");

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.Equal(expected: [VALIDATE + " --owner acme" + NO_KEY_SETTINGS], actual: tools.Calls);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task SetSettingsAreNotMissingAndTheLastSetLineCountsAsync()
    {
        FakeStartUpTools tools = new();
        EnvSettings settings = Settings(
            sets: [.. Signed, new(Name: "GIT_USER_NAME", Value: ReadOnlyMemory<byte>.Empty)]
        );

        (bool carryOn, _) = await this.RunAsync(tools: tools, settings: settings);

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.Equal(expected: [VALIDATE + " --missing GIT_USER_NAME", GPG], actual: tools.Calls);
    }

    [Theory]
    [InlineData("h", "t", "", "", true)]
    [InlineData("", "", "h", "t", true)]
    [InlineData("h", "", "", "t", true)]
    [InlineData("h", "", "", "", false)]
    [InlineData("", "t", "", "", false)]
    [InlineData("", "", "", "", false)]
    public async Task TheProxyIsAskedForWhenGhHostAndTheEnterpriseTokenAreBothSetAsync(
        string exportedHost,
        string exportedToken,
        string inheritedHost,
        string inheritedToken,
        bool proxy
    )
    {
        FakeStartUpTools tools = new();
        tools.Variables["GH_HOST"] = inheritedHost;
        tools.Variables["GH_ENTERPRISE_TOKEN"] = inheritedToken;
        List<EnvExport> exports = [];

        if (exportedHost.Length > 0)
        {
            exports.Add(new(Name: "GH_HOST", Value: Encoding.UTF8.GetBytes(exportedHost)));
        }

        if (exportedToken.Length > 0)
        {
            exports.Add(new(Name: "GH_ENTERPRISE_TOKEN", Value: Encoding.UTF8.GetBytes(exportedToken)));
        }

        (bool carryOn, _) = await this.RunAsync(tools: tools, settings: Settings(exports: exports));

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.Equal(
            expected: VALIDATE + NO_KEY_SETTINGS + (proxy ? " --gh-proxy" : string.Empty),
            actual: tools.Calls[0]
        );
    }

    [Fact]
    public async Task AnExportedEmptyValueHidesTheInheritedOneAsync()
    {
        FakeStartUpTools tools = new();
        tools.Variables["GH_HOST"] = "h";
        tools.Variables["GH_ENTERPRISE_TOKEN"] = "t";

        (bool carryOn, _) = await this.RunAsync(
            tools: tools,
            settings: Settings(exports: [new(Name: "GH_HOST", Value: ReadOnlyMemory<byte>.Empty)])
        );

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.Equal(expected: VALIDATE + NO_KEY_SETTINGS, actual: tools.Calls[0]);
    }

    [Fact]
    public async Task ErrorsAndTheirHintsArePrintedThenTheRunDiesAsync()
    {
        FakeStartUpTools tools = new()
        {
            Validate = FakeStartUpTools.Answer(
                status: 0,
                output: "error one\nhint fix one\nhint  and more\nerror two\n\n"
            ),
        };

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, settings: Settings(sets: Signed));

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected:
            [
                "text \n✗ one\n",
                "text   fix one\n",
                "text    and more\n",
                "text \n✗ two\n",
                "die Config validation failed - fix the above and re-run",
            ],
            actual: log.Lines
        );
        Assert.Single(tools.Calls);
    }

    [Theory]
    [InlineData("hint first\n")]
    [InlineData("error one\nwarn x\n")]
    [InlineData("errors one\n")]
    [InlineData("error\n")]
    [InlineData("\nerror one\n")]
    public async Task ALineOneshotDoesNotApplyDiesAsync(string output)
    {
        FakeStartUpTools tools = new() { Validate = FakeStartUpTools.Answer(status: 0, output: output) };

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, settings: Settings(sets: Signed));

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected: "die Could not validate the config in /c: "
                + COMMAND
                + " config validate printed a line oneshot does not apply",
            actual: log.Lines[^1]
        );
        Assert.Single(tools.Calls);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(127)]
    public async Task NoAnswerDiesAsync(int status)
    {
        FakeStartUpTools tools = new() { Validate = FakeStartUpTools.Answer(status: status, output: "error one\n") };

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools: tools, settings: Settings(sets: Signed));

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected: ["die Could not validate the config in /c: " + COMMAND + " config validate gave no answer"],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task ASigningKeyNotInTheKeyringDiesAsync()
    {
        FakeStartUpTools tools = new();
        tools.CommandStatuses["gpg"] = 2;
        tools.Sockets.Add(SOCKET);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            settings: Settings(sets: Signed),
            socket: SOCKET
        );

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected:
            [
                "die Signing key "
                    + KEY
                    + " is set in .env but not found in the GPG keyring - import it with 'gpg --import <key-file>'",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: GPG, actual: tools.Calls[^1]);
    }

    [Fact]
    public async Task WithoutASocketTheAgentIsNotAskedAsync()
    {
        FakeStartUpTools tools = new();

        (bool carryOn, _) = await this.RunAsync(tools: tools, settings: Settings(sets: Signed), socket: SOCKET);

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.DoesNotContain(collection: tools.Calls, filter: static c =>
            c.StartsWith(value: "keys ", comparisonType: StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task AnAgentHoldingAKeyIsLeftAloneAsync()
    {
        FakeStartUpTools tools = new();
        tools.Sockets.Add(SOCKET);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            settings: Settings(sets: Signed),
            socket: SOCKET
        );

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.Equal(expected: "keys " + SOCKET, actual: tools.Calls[^1]);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task AnEmptyAgentIsGivenTheKeysAsync()
    {
        FakeStartUpTools tools = new() { KeyState = 1 };
        tools.Sockets.Add(SOCKET);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            settings: Settings(sets: Signed),
            socket: SOCKET
        );

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.Equal(expected: ["keys " + SOCKET, "ssh-add -q 2>null"], actual: tools.Calls.Skip(2).ToList());
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task KeysThatCannotBeLoadedAreNoticedAndDieAsync()
    {
        FakeStartUpTools tools = new() { KeyState = 1 };
        tools.Sockets.Add(SOCKET);
        tools.CommandStatuses["ssh-add"] = 1;

        (bool carryOn, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            settings: Settings(sets: Signed, webhook: "https://a"),
            socket: SOCKET
        );

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected:
            [
                "discord payload host-health --title Host Health: ssh_agent_no_keys --message Cannot preload SSH keys: no "
                    + "SSH keys could be loaded into the agent at `"
                    + SOCKET
                    + "` - import a key with 'ssh-add <key-file>' on the host.",
                "curl --silent --fail --max-time 5 -H Content-Type: application/json -d {\"payload\":1} https://a >null",
                "record /state /state/.host_health_ssh_agent_no_keys__global.state 1766000000\n",
            ],
            actual: tools.Calls.Skip(4).ToList()
        );
        Assert.Equal(
            expected: ["die ssh-add: no SSH keys could be loaded - import a key with 'ssh-add <key-file>'"],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task AnUnreachableAgentIsNoticedAndDiesAsync()
    {
        FakeStartUpTools tools = new() { KeyState = 4 };
        tools.Sockets.Add(SOCKET);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            settings: Settings(sets: Signed, webhook: "https://a"),
            socket: SOCKET
        );

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.StartsWith(
            expectedStartString: "discord payload host-health --title Host Health: ssh_agent_down --message Cannot preload SSH keys: the agent at `"
                + SOCKET
                + "` is unreachable",
            actualString: tools.Calls[3],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: "record /state " + DOWN_STATE + " 1766000000\n", actual: tools.Calls[^1]);
        Assert.Equal(
            expected:
            [
                "die ssh-add: cannot connect to the agent at "
                    + SOCKET
                    + " - the socket exists but nothing is listening on it",
            ],
            actual: log.Lines
        );
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(134)]
    public async Task AnAgentThatCannotBeAskedIsWarnedAboutNoticedAndDiesAsync(int status)
    {
        FakeStartUpTools tools = new() { KeyState = status };
        tools.Sockets.Add(SOCKET);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            settings: Settings(sets: Signed),
            socket: SOCKET
        );

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected:
            [
                "warn "
                    + COMMAND
                    + " agent ssh-key-state failed (exit "
                    + status.ToString(CultureInfo.InvariantCulture)
                    + "); cannot tell whether the agent holds a key",
                "die Cannot tell whether the agent at "
                    + SOCKET
                    + " holds a key - "
                    + COMMAND
                    + " agent ssh-key-state gave no answer",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: "keys " + SOCKET, actual: tools.Calls[^1]);
    }

    [Fact]
    public async Task ARecentNoticeIsNotSentAgainButTheRunStillDiesAsync()
    {
        FakeStartUpTools tools = new() { KeyState = 4 };
        tools.Sockets.Add(SOCKET);
        tools.Files[DOWN_STATE] = "1765999990\n"u8.ToArray();

        (bool carryOn, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            settings: Settings(sets: Signed, webhook: "https://a"),
            socket: SOCKET
        );

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(expected: "keys " + SOCKET, actual: tools.Calls[^1]);
        Assert.StartsWith(
            expectedStartString: "die ssh-add: cannot connect",
            actualString: log.Lines[^1],
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARecordedTimeBashCannotReadEndsTheRunWithoutDieAsync()
    {
        FakeStartUpTools tools = new() { KeyState = 4 };
        tools.Sockets.Add(SOCKET);
        tools.Files[DOWN_STATE] = "08\n"u8.ToArray();

        (bool carryOn, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            settings: Settings(sets: Signed, webhook: "https://a"),
            socket: SOCKET
        );

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected:
            [
                "warn Discord: the time in " + DOWN_STATE + " is not a number bash can read; not sending the notice",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: "keys " + SOCKET, actual: tools.Calls[^1]);
    }

    [Fact]
    public async Task APayloadThatCannotBeBuiltIsWarnedAboutAndTheRunDiesAsync()
    {
        FakeStartUpTools tools = new()
        {
            KeyState = 4,
            Discord = FakeStartUpTools.Answer(status: 3, output: string.Empty),
        };
        tools.Sockets.Add(SOCKET);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(
            tools: tools,
            settings: Settings(sets: Signed, webhook: "https://a"),
            socket: SOCKET
        );

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected:
            [
                "warn " + COMMAND + " discord payload host-health failed (exit 3)",
                "warn Discord: failed to build host health payload",
                "die ssh-add: cannot connect to the agent at "
                    + SOCKET
                    + " - the socket exists but nothing is listening on it",
            ],
            actual: log.Lines
        );
    }

    private static EnvSettings Settings(
        IReadOnlyList<EnvExport>? sets = null,
        IReadOnlyList<EnvExport>? exports = null,
        string webhook = ""
    )
    {
        return new(WebhookUrl: Encoding.UTF8.GetBytes(webhook), Exports: exports ?? [], Sets: sets ?? []);
    }

    private async Task<(bool CarryOn, FakeBashLog Log)> RunAsync(
        FakeStartUpTools tools,
        EnvSettings settings,
        string owner = "",
        string? socket = null
    )
    {
        FakeBashLog log = new();
        StartUpValues values = new(
            Command: Encoding.UTF8.GetBytes(COMMAND),
            EnvFile: Encoding.UTF8.GetBytes("/c/.env"),
            OneshotDirectory: "/o",
            CheckoutDirectory: "/o",
            OneshotDirectoryBytes: Encoding.UTF8.GetBytes("/o"),
            CheckoutDirectoryBytes: Encoding.UTF8.GetBytes("/o"),
            User: "me",
            StateDirectory: "/state",
            Owner: owner,
            Path: "/p",
            Home: "/h",
            SshAuthSock: socket,
            ConfigDirectory: "/c",
            ConfigDirectoryBytes: Encoding.UTF8.GetBytes("/c"),
            SshAuthSockBytes: socket is null ? null : Encoding.UTF8.GetBytes(socket),
            BlockedSignals: 0,
            Work: "/w",
            RetentionDays: "30"
        );
        bool carryOn = await new HostChecks(tools: tools, log: log).RunAsync(
            values: values,
            settings: settings,
            cancellationToken: this.CancellationToken()
        );

        return (carryOn, log);
    }
}
