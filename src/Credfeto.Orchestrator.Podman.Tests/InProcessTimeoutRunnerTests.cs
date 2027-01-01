using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// The in-process timeout around podman run (slice 137 of 140 of #252), where the parity fixture does not reach: being
// stopped, a command that cannot be run, podman's stdin, and the durations coreutils timeout takes and refuses
[SupportedOSPlatform("linux")]
public sealed class InProcessTimeoutRunnerTests : TestBase, IClassFixture<PodmanRunParityStub>
{
    private static readonly IReadOnlyList<string> Arguments = ["--kill-after=1s", "60", "podman", "run"];

    private readonly PodmanRunParityStub _stub;

    public InProcessTimeoutRunnerTests(PodmanRunParityStub stub)
    {
        this._stub = stub;
    }

    public static TheoryData<string> Durations => ["5", "0.5m", "1h", "2d", "1.5s", "0", "+1", ".5", "1e1", " 3"];

    public static TheoryData<string> InvalidDurations => ["soon", " -1", "5ss", "", "s", "5 ", "1x", "nan"];

    // GNU timeout passes the SIGTERM it is sent on to the group, then ends on it itself (143)
    [Fact]
    public async Task StoppingTheRunSendsTheGroupSigtermAndStillWaitsForItsStatusAsync()
    {
        (int status, byte[] output) = await this.StopAsync(behaviour: "sleep");

        Assert.Equal(expected: 143, actual: status);
        Assert.Equal(expected: "out"u8.ToArray(), actual: output);
    }

    // Being stopped starts the grace: a podman that ignores SIGTERM is SIGKILLed once it runs out (137)
    [Fact]
    public async Task StoppingARunThatIgnoresSigtermKillsItsGroupAfterTheGraceAsync()
    {
        (int status, byte[] output) = await this.StopAsync(behaviour: "ignore-term");

        Assert.Equal(expected: 137, actual: status);
        Assert.Equal(expected: "out"u8.ToArray(), actual: output);
    }

    [Fact]
    public async Task APodmanThatIsNotOnThePathAnswers127WithTimeoutsMessageAsync()
    {
        (int status, string errors) = await RunAsync(
            arguments: ["5", "no-such-podman"],
            environment: new(StringComparer.Ordinal) { ["PATH"] = this._stub.BinDirectory },
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 127, actual: status);
        Assert.Equal(
            expected: "timeout: failed to run command \u2018no-such-podman\u2019: No such file or directory\n",
            actual: errors
        );
    }

    [Fact]
    public async Task APodmanThatCannotBeRunAnswers126WithTimeoutsMessageAsync()
    {
        string program = Path.Combine(path1: this._stub.NewCaseDirectory(), path2: "podman");
        await File.WriteAllTextAsync(path: program, contents: "not a program", this.CancellationToken());
        File.SetUnixFileMode(path: program, mode: UnixFileMode.UserRead | UnixFileMode.UserWrite);

        (int status, string errors) = await RunAsync(
            arguments: ["5", program],
            environment: [with(StringComparer.Ordinal)],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 126, actual: status);
        Assert.Equal(
            expected: "timeout: failed to run command \u2018" + program + "\u2019: Permission denied\n",
            errors
        );
    }

    // Podman reads the end of its input at once, as it read /dev/null under timeout, and never this process's stdin
    [Fact]
    public async Task PodmansInputIsDevNullAsync()
    {
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        InProcessTimeoutRunner runner = new(
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            output: output,
            errors: errors
        );

        int status = await runner.RunAsync(arguments: ["30", "cat"], cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: 0, actual: output.Length);
        Assert.Equal(expected: 0, actual: errors.Length);
    }

    [Theory]
    [MemberData(nameof(Durations))]
    public async Task ADurationTimeoutTakesRunsTheCommandAsync(string duration)
    {
        (int status, string errors) = await RunAsync(
            arguments: ["--kill-after=" + duration, duration, "true"],
            environment: [with(StringComparer.Ordinal)],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: string.Empty, actual: errors);
    }

    [Theory]
    [MemberData(nameof(InvalidDurations))]
    public async Task ADurationTimeoutRefusesAnswers125WithItsMessageAsync(string duration)
    {
        (int status, string errors) = await RunAsync(
            arguments: [duration, "true"],
            environment: [with(StringComparer.Ordinal)],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 125, actual: status);
        Assert.Equal(
            expected: "timeout: invalid time interval \u2018"
                + duration
                + "\u2019\nTry 'timeout --help' for more information.\n",
            actual: errors
        );
    }

    [Fact]
    public async Task AnInvalidGraceIsRefusedBeforeTheDurationAsync()
    {
        (int status, string errors) = await RunAsync(
            arguments: ["--kill-after=later", "soon", "true"],
            environment: [with(StringComparer.Ordinal)],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 125, actual: status);
        Assert.StartsWith(
            expectedStartString: "timeout: invalid time interval \u2018later\u2019\n",
            actualString: errors,
            comparisonType: StringComparison.Ordinal
        );
    }

    // Runs the stand-in, stops the run once it is running, and returns the status and what it printed on stdout
    private async Task<(int Status, byte[] Output)> StopAsync(string behaviour)
    {
        string directory = await this.ScriptAsync(behaviour: behaviour);
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        InProcessTimeoutRunner runner = new(environment: this.Environment(directory), output: output, errors: errors);
        using CancellationTokenSource stop = new();

        ValueTask<int> run = runner.RunAsync(arguments: Arguments, cancellationToken: stop.Token);
        await WaitForStandInAsync(directory: directory, cancellationToken: this.CancellationToken());
        await stop.CancelAsync();
        int status = await run;

        return (status, output.ToArray());
    }

    private static async Task<(int Status, string Errors)> RunAsync(
        IReadOnlyList<string> arguments,
        Dictionary<string, string?> environment,
        CancellationToken cancellationToken
    )
    {
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        InProcessTimeoutRunner runner = new(environment: environment, output: output, errors: errors);

        int status = await runner.RunAsync(arguments: arguments, cancellationToken: cancellationToken);

        return (status, Encoding.UTF8.GetString(errors.ToArray()));
    }

    private async Task<string> ScriptAsync(string behaviour)
    {
        string directory = this._stub.NewCaseDirectory();
        CancellationToken cancellationToken = this.CancellationToken();
        await File.WriteAllTextAsync(Path.Combine(directory, "stdout"), "out", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(directory, "stderr"), string.Empty, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(directory, "status"), "0", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(directory, "behaviour"), behaviour, cancellationToken);

        return directory;
    }

    private Dictionary<string, string?> Environment(string directory)
    {
        return new(StringComparer.Ordinal)
        {
            ["PODMAN_RUN_PARITY_DIR"] = directory,
            ["PATH"] = this._stub.BinDirectory + ":" + System.Environment.GetEnvironmentVariable("PATH"),
        };
    }

    // The stand-in keeps its arguments as soon as it starts
    private static async Task WaitForStandInAsync(string directory, CancellationToken cancellationToken)
    {
        string argv = Path.Combine(path1: directory, path2: "argv");

        while (!File.Exists(argv))
        {
            await Task.Delay(millisecondsDelay: 20, cancellationToken: cancellationToken);
        }

        // and then prints; give it the moment it needs to reach its sleep
        await Task.Delay(millisecondsDelay: 200, cancellationToken: cancellationToken);
    }
}
