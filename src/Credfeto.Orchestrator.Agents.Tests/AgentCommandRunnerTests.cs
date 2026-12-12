using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

public sealed class AgentCommandRunnerTests : TestBase
{
    [Theory]
    [InlineData(SshKeyState.KEYS, 0)]
    [InlineData(SshKeyState.NO_KEYS, AgentCommandRunner.NoKeys)]
    [InlineData(SshKeyState.UNREACHABLE, AgentCommandRunner.Unreachable)]
    public async Task TheAnswerIsTheExitStatusAsync(SshKeyState state, int expected)
    {
        FakeSshAgentKeyState keys = new() { State = state };

        (int status, string error) = await this.RunAsync(keys: keys, args: "agent|ssh-key-state|--socket|/run/a.sock");

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: ["/run/a.sock"], actual: keys.Asked);
    }

    [Fact]
    public async Task AUsageErrorPrintsTheUsageAsync()
    {
        FakeSshAgentKeyState keys = new();

        (int status, string error) = await this.RunAsync(keys: keys, args: "agent|ssh-key-state");

        Assert.Equal(expected: AgentCommandRunner.Usage, actual: status);
        Assert.StartsWith(
            expectedStartString: "credfeto-orchestrator: agent ssh-key-state needs --socket <path>",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "Usage: credfeto-orchestrator agent ssh-key-state --socket <path>",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(keys.Asked);
    }

    [Fact]
    public async Task ARefusedQueryExitsThreeAsync()
    {
        FakeSshAgentKeyState keys = new()
        {
            Failure = new AgentRefusedException("the agent holds a key of a type the tool does not judge"),
        };

        (int status, string error) = await this.RunAsync(keys: keys, args: "agent|ssh-key-state|--socket|s");

        Assert.Equal(expected: AgentCommandRunner.Refused, actual: status);
        Assert.Equal(
            expected: "credfeto-orchestrator: agent: the agent holds a key of a type the tool does not judge\n",
            actual: error
        );
    }

    [Fact]
    public async Task ACancelledQueryExits130Async()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        await using StringWriter error = new();

        int status = await new AgentCommandRunner(
            keys: new FakeSshAgentKeyState(),
            stopper: new FakeSshAgentStopper(),
            rawArguments: static () => null
        ).RunAsync(args: ["agent", "ssh-key-state", "--socket", "s"], error: error, cancellationToken: cancelled.Token);

        Assert.Equal(expected: AgentCommandRunner.Cancelled, actual: status);
    }

    [Fact]
    public async Task TheDefaultRunnerAsksARealSocketAsync()
    {
        using TestDirectory directory = new();
        await using StringWriter error = new();

        int status = await AgentCommandRunner
            .CreateDefault(rawArguments: static () => null)
            .RunAsync(
                args: ["agent", "ssh-key-state", "--socket", Path.Combine(path1: directory.Path, path2: "none.sock")],
                error: error,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: AgentCommandRunner.Unreachable, actual: status);
    }

    [Fact]
    public async Task StopAsksTheStopperAndExitsZeroAsync()
    {
        FakeSshAgentStopper stopper = new();
        FakeSshAgentKeyState keys = new();

        (int status, string error) = await this.RunAsync(
            keys: keys,
            args: "agent|stop-ssh-agent|--socket|/run/a.sock|--user|me",
            stopper: stopper
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: ["/run/a.sock me"], actual: stopper.Asked);
        Assert.Empty(keys.Asked);
    }

    [Fact]
    public async Task ARefusedStopExitsThreeAsync()
    {
        FakeSshAgentStopper stopper = new()
        {
            Failure = new AgentRefusedException("the user name is not in the passwd file"),
        };

        (int status, string error) = await this.RunAsync(
            keys: new FakeSshAgentKeyState(),
            args: "agent|stop-ssh-agent|--socket|s|--user|u",
            stopper: stopper
        );

        Assert.Equal(expected: AgentCommandRunner.Refused, actual: status);
        Assert.Equal(
            expected: "credfeto-orchestrator: agent: the user name is not in the passwd file\n",
            actual: error
        );
    }

    [Fact]
    public async Task AStopWithoutItsUserIsAUsageErrorAsync()
    {
        FakeSshAgentStopper stopper = new();

        (int status, string error) = await this.RunAsync(
            keys: new FakeSshAgentKeyState(),
            args: "agent|stop-ssh-agent|--socket|s",
            stopper: stopper
        );

        Assert.Equal(expected: AgentCommandRunner.Usage, actual: status);
        Assert.Contains(
            expectedSubstring: "credfeto-orchestrator agent stop-ssh-agent --socket <path> --user <name>",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(stopper.Asked);
    }

    [Theory]
    [InlineData("/tmp/agent-ff.sock", "2f746d702f6167656e742dff2e736f636b")]
    [InlineData("/tmp/agent-c3.sock", "2f746d702f6167656e742dc32e736f636b")]
    [InlineData("/tmp/agent-fffd.sock", "2f746d702f6167656e742defbfbd2e736f636b")]
    public async Task ASocketPathThatIsNotUtf8IsAskedAboutByItsBytesAsync(string name, string hex)
    {
        Assert.NotEmpty(name);
        FakeSshAgentKeyState keys = new();
        byte[] bytes = Convert.FromHexString(hex);
        string socket = Encoding.UTF8.GetString(bytes);

        (int status, string error) = await this.RunAsync(
            keys: keys,
            args: "agent|ssh-key-state|--socket|" + socket,
            rawArguments: () => CommandLine(bytes)
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: [hex], actual: keys.AskedBytes);
    }

    [Theory]
    [InlineData("unreadable")]
    [InlineData("another path")]
    [InlineData("no arguments")]
    public async Task ASocketPathThatIsNotUtf8WhoseBytesCannotBeReadIsRefusedAsync(string commandLine)
    {
        FakeSshAgentKeyState keys = new();
        byte[] other = Convert.FromHexString("2f746d702f6f746865722dff2e736f636b");

        (int status, string error) = await this.RunAsync(
            keys: keys,
            args: "agent|ssh-key-state|--socket|/tmp/agent-\uFFFD.sock",
            rawArguments: () =>
                commandLine switch
                {
                    "another path" => CommandLine(other),
                    "no arguments" => [],
                    _ => null,
                }
        );

        Assert.Equal(expected: AgentCommandRunner.Refused, actual: status);
        Assert.Equal(
            expected: "credfeto-orchestrator: agent: the socket path is not UTF-8 and its bytes cannot be read\n",
            actual: error
        );
        Assert.Empty(keys.Asked);
    }

    [Fact]
    public async Task AUtf8SocketPathNeverReadsTheCommandLineAsync()
    {
        FakeSshAgentKeyState keys = new();

        (int status, _) = await this.RunAsync(
            keys: keys,
            args: "agent|ssh-key-state|--socket|/tmp/é.sock",
            rawArguments: () => throw new InvalidOperationException("The command line should not be read")
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: ["2f746d702fc3a92e736f636b"], actual: keys.AskedBytes);
    }

    [Fact]
    public async Task AnEmptySocketPathIsUnreachableAsync()
    {
        await using StringWriter error = new();

        int status = await AgentCommandRunner
            .CreateDefault(rawArguments: static () => null)
            .RunAsync(
                args: ["agent", "ssh-key-state", "--socket", string.Empty],
                error: error,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: AgentCommandRunner.Unreachable, actual: status);
        Assert.Equal(expected: string.Empty, actual: error.ToString());
    }

    // The command line of the tool run with the socket path's bytes last
    private static IReadOnlyList<ReadOnlyMemory<byte>> CommandLine(byte[] socket)
    {
        return
        [
            "credfeto-orchestrator"u8.ToArray(),
            "agent"u8.ToArray(),
            "ssh-key-state"u8.ToArray(),
            "--socket"u8.ToArray(),
            socket,
        ];
    }

    private async Task<(int Status, string Error)> RunAsync(
        FakeSshAgentKeyState keys,
        string args,
        FakeSshAgentStopper? stopper = null,
        Func<IReadOnlyList<ReadOnlyMemory<byte>>?>? rawArguments = null
    )
    {
        await using StringWriter error = new();

        int status = await new AgentCommandRunner(
            keys: keys,
            stopper: stopper ?? new FakeSshAgentStopper(),
            rawArguments: rawArguments ?? (static () => null)
        ).RunAsync(args: args.Split('|'), error: error, cancellationToken: this.CancellationToken());

        return (status, error.ToString());
    }
}
