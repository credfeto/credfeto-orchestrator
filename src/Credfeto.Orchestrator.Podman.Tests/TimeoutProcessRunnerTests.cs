using System;
using System.Collections.Generic;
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

        ValueTask<int> run = runner.RunAsync(
            arguments: ["--kill-after=10s", "60", "podman", "run"],
            cancellationToken: stop.Token
        );
        await WaitForStandInAsync(directory: directory, cancellationToken: this.CancellationToken());
        await stop.CancelAsync();
        int status = await run;

        // timeout passes SIGTERM to podman, which ends on it, and then ends itself on the same signal: 128 + 15
        Assert.Equal(expected: 143, actual: status);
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
