using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// run-container through the command runner with a fake timeout: what it starts, the status file and the status it
// exits with, the dry run, and every way it refuses or fails before anything starts
public sealed class PodmanRunTests : TestBase, IDisposable
{
    private const string OPTIONS = "podman|run-container|--timeout|5400|--kill-after|60s|--logged-arguments|3";

    private static readonly byte[] Arguments = Encoding.UTF8.GetBytes("run\0--rm\0image\0--print\0the prompt\n\0");

    private readonly string _directory = Directory.CreateTempSubdirectory("podman-run-").FullName;

    private string StatusFile => Path.Combine(path1: this._directory, path2: "status");

    public void Dispose()
    {
        Directory.Delete(path: this._directory, recursive: true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(124)]
    [InlineData(125)]
    [InlineData(127)]
    [InlineData(137)]
    [InlineData(143)]
    [InlineData(255)]
    public async Task TimeoutRunsPodmanAndItsStatusIsTheAnswerAsync(int timeoutStatus)
    {
        FakePodmanSessionRunner session = new() { Status = timeoutStatus };
        await File.WriteAllTextAsync(path: this.StatusFile, contents: "old", this.CancellationToken());

        (int status, string error) = await this.RunAsync(session: session, args: this.Live(), input: Arguments);

        Assert.Equal(expected: timeoutStatus, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        IReadOnlyList<string> ran = Assert.Single(session.Ran);
        Assert.Equal(
            expected: ["--kill-after=60s", "5400", "podman", "run", "--rm", "image", "--print", "the prompt\n"],
            actual: ran
        );
        Assert.Equal(
            expected: "started\n" + timeoutStatus.ToString(CultureInfo.InvariantCulture) + "\n",
            actual: await File.ReadAllTextAsync(path: this.StatusFile, cancellationToken: this.CancellationToken())
        );
    }

    [Theory]
    [InlineData("3", "timeout --kill-after=60s 5400 podman run --rm image # 2 more arguments not logged")]
    [InlineData("5", "timeout --kill-after=60s 5400 podman run --rm image --print 'the prompt\n'")]
    [InlineData("0", "timeout --kill-after=60s 5400 podman # 5 more arguments not logged")]
    public async Task ADryRunLogsOnlyTheLoggedArgumentsAndStartsNothingAsync(string logged, string line)
    {
        FakePodmanSessionRunner session = new();
        string args =
            "podman|run-container|--timeout|5400|--kill-after|60s|--logged-arguments|" + logged + "|--dry-run";

        (int status, string error) = await this.RunAsync(session: session, args: args, input: Arguments);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: PodmanWrites.DryRunPrefix + line + "\n", actual: error);
        Assert.Empty(session.Ran);
        Assert.False(condition: File.Exists(this.StatusFile), userMessage: "a dry run writes no status file");
    }

    [Fact]
    public async Task ADryRunNeverLogsThePromptAsync()
    {
        FakePodmanSessionRunner session = new();

        (_, string error) = await this.RunAsync(session: session, args: OPTIONS + "|--dry-run", input: Arguments);

        Assert.DoesNotContain(
            expectedSubstring: "prompt",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: "--print",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("", "no podman arguments were given on stdin", false)]
    [InlineData("", "no podman arguments were given on stdin", true)]
    [InlineData("72756E", "the podman arguments on stdin do not end with a NUL", false)]
    [InlineData("72756E", "the podman arguments on stdin do not end with a NUL", true)]
    [InlineData("72756E00FF00", "a podman argument on stdin is not UTF-8", false)]
    [InlineData("72756E00FF00", "a podman argument on stdin is not UTF-8", true)]
    [InlineData("72756E00", "--logged-arguments is more than the podman arguments given", false)]
    [InlineData("72756E00", "--logged-arguments is more than the podman arguments given", true)]
    public async Task ARunItCannotDoAsBashIsRefusedBeforeAnythingStartsAsync(string hex, string message, bool dryRun)
    {
        FakePodmanSessionRunner session = new();
        string args = dryRun ? OPTIONS + "|--dry-run" : this.Live();

        (int status, string error) = await this.RunAsync(
            session: session,
            args: args,
            input: Convert.FromHexString(hex)
        );

        Assert.Equal(expected: PodmanWriteCommandRunner.Refused, actual: status);
        Assert.Equal(expected: "credfeto-orchestrator: podman: " + message + "\n", actual: error);
        Assert.Empty(session.Ran);
        Assert.False(condition: File.Exists(this.StatusFile), userMessage: "nothing is written before a refusal");
    }

    [Fact]
    public async Task AStatusFileItCannotWriteIsRefusedAsync()
    {
        FakePodmanSessionRunner session = new();
        string args = OPTIONS + "|--status-file|" + this._directory;

        (int status, string error) = await this.RunAsync(session: session, args: args, input: Arguments);

        Assert.Equal(expected: PodmanWriteCommandRunner.Refused, actual: status);
        Assert.StartsWith(
            expectedStartString: "credfeto-orchestrator: podman: the status file could not be written: ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(session.Ran);
    }

    [Fact]
    public async Task ATimeoutThatCannotStartLeavesTheStatusFileEmptyAndExits125Async()
    {
        FakePodmanSessionRunner session = new() { Failure = new PodmanException("timeout could not be started: gone") };

        (int status, string error) = await this.RunAsync(session: session, args: this.Live(), input: Arguments);

        Assert.Equal(expected: PodmanWriteCommandRunner.Failed, actual: status);
        Assert.Equal(expected: "credfeto-orchestrator: podman: timeout could not be started: gone\n", actual: error);
        Assert.Equal(
            expected: string.Empty,
            actual: await File.ReadAllTextAsync(path: this.StatusFile, cancellationToken: this.CancellationToken())
        );
    }

    [Fact]
    public async Task ACancelledRunThatNeverStartedLeavesTheStatusFileEmptyAsync()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        FakePodmanSessionRunner session = new();
        await using MemoryStream input = new(Arguments);
        await using StringWriter error = new();

        int status = await new PodmanWriteCommandRunner(
            podman: new FakePodmanWriteRunner(),
            session: session,
            input: () => input
        ).RunAsync(args: this.Live().Split('|'), error: error, cancellationToken: cancelled.Token);

        Assert.Equal(expected: PodmanWriteCommandRunner.Cancelled, actual: status);
        Assert.Empty(session.Ran);
        Assert.False(
            condition: File.Exists(this.StatusFile) && new FileInfo(this.StatusFile).Length != 0,
            userMessage: "a run that never started leaves no \"started\""
        );
    }

    [Fact]
    public async Task ARunnerWithoutASessionRunnerCannotRunContainersAsync()
    {
        await using StringWriter error = new();

        int status = await new PodmanWriteCommandRunner(new FakePodmanWriteRunner()).RunAsync(
            args: this.Live().Split('|'),
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: PodmanWriteCommandRunner.Failed, actual: status);
        Assert.Equal(
            expected: "credfeto-orchestrator: podman: this runner cannot run containers\n",
            actual: error.ToString()
        );
    }

    [Fact]
    public async Task AUsageErrorPrintsTheRunContainerUsageAsync()
    {
        FakePodmanSessionRunner session = new();

        (int status, string error) = await this.RunAsync(
            session: session,
            args: "podman|run-container|--timeout|5",
            input: Arguments
        );

        Assert.Equal(expected: PodmanWriteCommandRunner.Usage, actual: status);
        Assert.Contains(
            expectedSubstring: "credfeto-orchestrator podman run-container --timeout <duration>",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(session.Ran);
    }

    private string Live()
    {
        return OPTIONS + "|--status-file|" + this.StatusFile;
    }

    private async Task<(int Status, string Error)> RunAsync(FakePodmanSessionRunner session, string args, byte[] input)
    {
        await using MemoryStream stdin = new(input);
        await using StringWriter error = new();

        int status = await new PodmanWriteCommandRunner(
            podman: new FakePodmanWriteRunner(),
            session: session,
            input: () => stdin
        ).RunAsync(args: args.Split('|'), error: error, cancellationToken: this.CancellationToken());

        return (status, error.ToString());
    }
}
