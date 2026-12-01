using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// Every podman run fixture case, run through the tool's run-container with the real timeout and the fixture's podman
// stand-in: the run must return what bash's run returned, pass podman's and timeout's output through as bash left it
// in the files, give podman the same arguments and write "started" and the status to the status file, or refuse the
// cases marked "refuses" before anything starts; asked with --dry-run, it must log the case's dry_run line and start
// nothing. A case marked timeout_dependent is compared only where timeout --version prints the version the fixture was
// recorded with.
[SupportedOSPlatform("linux")]
public sealed class PodmanRunParityTests : TestBase, IClassFixture<PodmanRunParityStub>
{
    private readonly PodmanRunParityStub _stub;

    public PodmanRunParityTests(PodmanRunParityStub stub)
    {
        this._stub = stub;
    }

    public static Task<TheoryData<int, string>> CasesAsync()
    {
        return PodmanRunParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheRunMatchesTheShellFunctionAsync(int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        PodmanRunParityCase parity = await PodmanRunParityFixture.CaseAsync(
            index: index,
            cancellationToken: cancellationToken
        );

        RunResult run = await this.RunAsync(parity: parity, dryRun: false, cancellationToken: cancellationToken);

        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
        {
            Assert.Equal(expected: PodmanWriteCommandRunner.Refused, actual: run.Status);
            Assert.Equal(expected: string.Empty, actual: run.ArgvSha256);
            Assert.Equal(expected: string.Empty, actual: run.StatusFile);

            return;
        }

        if (parity.TimeoutDependent && !await SameTimeoutAsync(cancellationToken))
        {
            return;
        }

        byte[] expected = PrintfEscapes.Decode(parity.Stdout);
        byte[] actual = parity.SameFile ? [.. run.Output, .. run.Errors] : run.Output;
        Assert.Equal(
            expected: Describe(name: name, status: parity.Status, output: expected),
            actual: Describe(name: name, status: run.Status, output: actual)
        );

        if (!parity.SameFile)
        {
            Assert.Equal(
                expected: Convert.ToHexString(PrintfEscapes.Decode(parity.Stderr)),
                actual: Convert.ToHexString(run.Errors)
            );
        }

        Assert.Equal(expected: string.Empty, actual: run.Error);
        Assert.Equal(expected: name + ": " + parity.ArgvSha256, actual: name + ": " + run.ArgvSha256);
        Assert.Equal(
            expected: "started\n" + parity.Status.ToString(CultureInfo.InvariantCulture) + "\n",
            actual: run.StatusFile
        );
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task ADryRunLogsTheCommandAndStartsNothingAsync(int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        PodmanRunParityCase parity = await PodmanRunParityFixture.CaseAsync(
            index: index,
            cancellationToken: cancellationToken
        );

        RunResult run = await this.RunAsync(parity: parity, dryRun: true, cancellationToken: cancellationToken);

        Assert.Equal(expected: string.Empty, actual: run.ArgvSha256);
        Assert.Empty(run.Output);
        Assert.Empty(run.Errors);
        Assert.Equal(expected: string.Empty, actual: run.StatusFile);

        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
        {
            Assert.Equal(expected: PodmanWriteCommandRunner.Refused, actual: run.Status);

            return;
        }

        Assert.Equal(expected: name + ": " + parity.DryRun + "\n", actual: name + ": " + run.Error);
        Assert.Equal(expected: 0, actual: run.Status);
    }

    private static string Describe(string name, int status, ReadOnlySpan<byte> output)
    {
        return $"{name}: status {status.ToString(CultureInfo.InvariantCulture)}, left {Convert.ToHexString(output)}";
    }

    private static async Task<bool> SameTimeoutAsync(CancellationToken cancellationToken)
    {
        string recorded = await PodmanRunParityFixture.TimeoutVersionAsync(cancellationToken);
        using Process process = new();
        process.StartInfo = new("timeout", "--version") { RedirectStandardOutput = true, UseShellExecute = false };
        process.Start();
        string version = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        return StringComparer.Ordinal.Equals(x: version.Split('\n')[0], y: recorded);
    }

    // Runs the case through the command runner: the arguments on its stdin as bash's printf '%s\0' writes them, the
    // stand-in first on timeout's PATH, and timeout's stdout and stderr copied to two streams
    private async Task<RunResult> RunAsync(PodmanRunParityCase parity, bool dryRun, CancellationToken cancellationToken)
    {
        string directory = await this.ScriptAsync(parity: parity, cancellationToken: cancellationToken);
        string statusFile = Path.Combine(path1: directory, path2: "run-status");

        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        await using MemoryStream input = new([.. parity.Arguments.SelectMany(argument => argument.Append((byte)0))]);
        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["PODMAN_RUN_PARITY_DIR"] = directory,
            ["PATH"] = this._stub.BinDirectory + ":" + Environment.GetEnvironmentVariable("PATH"),
            ["LC_ALL"] = "C.UTF-8",
        };
        TimeoutProcessRunner session = new(
            executable: "timeout",
            environment: environment,
            output: output,
            errors: errors
        );

        await using StringWriter error = new();
        int status = await new PodmanWriteCommandRunner(
            podman: new FakePodmanWriteRunner(),
            session: session,
            input: () => input
        ).RunAsync(
            args: Arguments(parity: parity, statusFile: statusFile, dryRun: dryRun),
            error: error,
            cancellationToken: cancellationToken
        );

        string argv = Path.Combine(path1: directory, path2: "argv");
        string sha = File.Exists(argv)
            ? Convert.ToHexStringLower(
                SHA256.HashData(await File.ReadAllBytesAsync(path: argv, cancellationToken: cancellationToken))
            )
            : string.Empty;

        return new(
            Status: status,
            Error: error.ToString(),
            Output: output.ToArray(),
            Errors: errors.ToArray(),
            ArgvSha256: sha,
            StatusFile: await File.ReadAllTextAsync(path: statusFile, cancellationToken: cancellationToken)
        );
    }

    // What the stand-in prints, does and returns, in a fresh case directory, with an empty status file there
    private async Task<string> ScriptAsync(PodmanRunParityCase parity, CancellationToken cancellationToken)
    {
        string directory = this._stub.NewCaseDirectory();
        Dictionary<string, string> files = new(StringComparer.Ordinal)
        {
            ["stdout"] = parity.PodmanStdout,
            ["stderr"] = parity.PodmanStderr,
            ["status"] = parity.PodmanStatus.ToString(CultureInfo.InvariantCulture),
            ["behaviour"] = parity.PodmanBehaviour,
            ["run-status"] = string.Empty,
        };

        foreach ((string name, string contents) in files)
        {
            await File.WriteAllTextAsync(
                path: Path.Combine(path1: directory, path2: name),
                contents: contents,
                cancellationToken: cancellationToken
            );
        }

        return directory;
    }

    // The tool command lib/podman asks for the case's run
    private static List<string> Arguments(PodmanRunParityCase parity, string statusFile, bool dryRun)
    {
        List<string> args =
        [
            "podman",
            "run-container",
            "--timeout",
            parity.Timeout,
            "--kill-after",
            parity.KillAfter,
            "--logged-arguments",
            parity.LoggedArguments.ToString(CultureInfo.InvariantCulture),
            "--status-file",
            statusFile,
        ];

        if (dryRun)
        {
            args.Add("--dry-run");
        }

        return args;
    }

    [DebuggerDisplay("Status={Status}")]
    private sealed record RunResult(
        int Status,
        string Error,
        byte[] Output,
        byte[] Errors,
        string ArgvSha256,
        string StatusFile
    );
}
