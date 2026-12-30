using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

[SupportedOSPlatform("linux")]
public sealed class TimeoutProcessRunnerTests : TestBase, IClassFixture<PodmanRunParityStub>
{
    private readonly PodmanRunParityStub _stub;

    public TimeoutProcessRunnerTests(PodmanRunParityStub stub)
    {
        this._stub = stub;
    }

    [Fact]
    public async Task StoppingTheRunSendsTimeoutSigtermAndStillWaitsForItsStatusAsync()
    {
        // What this timeout exits with when it is sent SIGTERM itself (GNU timeout ends on the signal it passed on,
        // 143; other builds report 124): the runner must hand back exactly that
        int expected = await SignalledTimeoutStatusAsync(
            directory: await this.ScriptAsync(behaviour: "sleep"),
            environment: this.Environment,
            cancellationToken: this.CancellationToken()
        );
        string directory = await this.ScriptAsync(behaviour: "sleep");
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        TimeoutProcessRunner runner = new(
            executable: "timeout",
            environment: this.Environment(directory),
            output: output,
            errors: errors
        );
        using CancellationTokenSource stop = new();

        ValueTask<int> run = runner.RunAsync(arguments: Arguments, cancellationToken: stop.Token);
        await WaitForStandInAsync(directory: directory, cancellationToken: this.CancellationToken());
        await stop.CancelAsync();
        int status = await run;

        Assert.Contains(expected: expected, collection: [124, 143]);
        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: "out"u8.ToArray(), actual: output.ToArray());
    }

    [Fact]
    public async Task ATimeoutThatCannotBeStartedThrowsAsync()
    {
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        TimeoutProcessRunner runner = new(
            executable: Path.Combine(path1: this._stub.BinDirectory, path2: "no-such-timeout"),
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            output: output,
            errors: errors
        );

        await Assert.ThrowsAsync<PodmanException>(async () =>
            await runner.RunAsync(arguments: ["1", "podman"], cancellationToken: this.CancellationToken())
        );
    }

    // A command run in the tick's own process: timeout reads the end of its input at once, as the command's child read
    // /dev/null, and never this process's own stdin
    [Fact]
    public async Task ACommandsTimeoutReadsTheEndOfItsInputAsync()
    {
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        TimeoutProcessRunner runner = new(
            executable: "timeout",
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            output: output,
            errors: errors,
            endedInput: true
        );

        int status = await runner.RunAsync(arguments: ["30", "cat"], cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: 0, actual: output.Length);
    }

    private static readonly IReadOnlyList<string> Arguments = ["--kill-after=10s", "60", "podman", "run"];

    // Runs timeout as the runner would, sends it SIGTERM with kill(1) once the stand-in runs, and returns its status
    private static async Task<int> SignalledTimeoutStatusAsync(
        string directory,
        Func<string, Dictionary<string, string?>> environment,
        CancellationToken cancellationToken
    )
    {
        using Process timeout = new();
        timeout.StartInfo = new("timeout") { UseShellExecute = false, RedirectStandardOutput = true };

        foreach (string argument in Arguments)
        {
            timeout.StartInfo.ArgumentList.Add(argument);
        }

        foreach ((string name, string? value) in environment(directory))
        {
            timeout.StartInfo.Environment[name] = value;
        }

        timeout.Start();
        await Task.WhenAll(
            timeout.StandardOutput.BaseStream.CopyToAsync(destination: Stream.Null, cancellationToken),
            TerminateWhenStandInRunsAsync(directory: directory, pid: timeout.Id, cancellationToken: cancellationToken),
            timeout.WaitForExitAsync(cancellationToken)
        );

        return timeout.ExitCode;
    }

    private static async Task TerminateWhenStandInRunsAsync(
        string directory,
        int pid,
        CancellationToken cancellationToken
    )
    {
        await WaitForStandInAsync(directory: directory, cancellationToken: cancellationToken);

        using Process kill = Process.Start("kill", ["-TERM", pid.ToString(CultureInfo.InvariantCulture)]);
        await kill.WaitForExitAsync(cancellationToken);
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
