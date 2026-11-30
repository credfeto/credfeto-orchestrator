using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// Every podman writes fixture case, run through the tool's write with the fixture's podman stand-in: the write must
// return what the shell function did, pass podman's output through as the function did (bash sent both of podman's
// streams to stderr, or hid them) and make the same podman calls, or refuse the cases marked "refuses"; asked with
// --dry-run, it must log the case's dry_run line and call no podman
[SupportedOSPlatform("linux")]
public sealed class PodmanWritesParityTests : TestBase, IClassFixture<PodmanParityStub>
{
    private readonly PodmanParityStub _stub;

    public PodmanWritesParityTests(PodmanParityStub stub)
    {
        this._stub = stub;
    }

    public static Task<TheoryData<int, string>> CasesAsync()
    {
        return PodmanWritesParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheWriteMatchesTheShellFunctionAsync(int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        PodmanWritesParityCase parity = await PodmanWritesParityFixture.CaseAsync(
            index: index,
            cancellationToken: cancellationToken
        );
        Assert.Equal(expected: string.Empty, actual: parity.Stdout);

        (int status, string error, byte[] output, IReadOnlyList<string> calls) = await this.RunAsync(
            parity: parity,
            dryRun: false,
            cancellationToken: cancellationToken
        );

        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
        {
            Assert.Equal(expected: PodmanWriteCommandRunner.Refused, actual: status);
            Assert.Empty(calls);

            return;
        }

        Assert.Equal(
            expected: Describe(name: name, status: parity.Status, output: PrintfEscapes.Decode(parity.Stderr)),
            actual: Describe(name: name, status: status, output: output)
        );
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: parity.Calls, actual: calls);
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task ADryRunLogsTheCommandAndCallsNoPodmanAsync(int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        PodmanWritesParityCase parity = await PodmanWritesParityFixture.CaseAsync(
            index: index,
            cancellationToken: cancellationToken
        );

        (int status, string error, byte[] output, IReadOnlyList<string> calls) = await this.RunAsync(
            parity: parity,
            dryRun: true,
            cancellationToken: cancellationToken
        );

        Assert.Empty(calls);
        Assert.Empty(output);

        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
        {
            Assert.Equal(expected: PodmanWriteCommandRunner.Refused, actual: status);

            return;
        }

        Assert.Equal(expected: name + ": " + parity.DryRun + "\n", actual: name + ": " + error);
        Assert.Equal(expected: 0, actual: status);
    }

    private static string Describe(string name, int status, ReadOnlySpan<byte> output)
    {
        return $"{name}: status {status.ToString(CultureInfo.InvariantCulture)}, printed {Convert.ToHexString(output)}";
    }

    // The tool command lib/podman asks for the case's function; an argument that is not UTF-8 reaches .NET with the bad
    // bytes replaced, as it would on the command line
    private static List<string> Arguments(PodmanWritesParityCase parity)
    {
        string argument = Encoding.UTF8.GetString(PrintfEscapes.Decode(parity.Argument));

        if (StringComparer.Ordinal.Equals(x: parity.Function, y: "pull_image"))
        {
            return ["podman", "pull-image", "--image", argument];
        }

        if (StringComparer.Ordinal.Equals(x: parity.Function, y: "cleanup_dangling_images"))
        {
            return ["podman", "prune-images"];
        }

        Assert.Equal(expected: "remove_container", actual: parity.Function);

        return StringComparer.Ordinal.Equals(x: parity.Mode, y: "quiet")
            ? ["podman", "remove-container", "--name", argument, "--hide-output"]
            : ["podman", "remove-container", "--name", argument];
    }

    // Runs the case's write through the command runner, with podman's stdout and stderr copied to one stream in the
    // order they reach it (the stand-in prints its stdout before its stderr, as the recorded stderr holds them)
    private async Task<(int Status, string Error, byte[] Output, IReadOnlyList<string> Calls)> RunAsync(
        PodmanWritesParityCase parity,
        bool dryRun,
        CancellationToken cancellationToken
    )
    {
        string directory = this._stub.NewCaseDirectory();
        await PodmanParityStub.ScriptResponsesAsync(
            directory: directory,
            responses: parity.Responses,
            cancellationToken: cancellationToken
        );
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        PodmanProcessRunner podman = new(
            executable: this._stub.Executable,
            workingDirectory: directory,
            environment: new Dictionary<string, string?>(StringComparer.Ordinal) { ["PODMAN_PARITY_DIR"] = directory },
            output: output,
            errors: errors
        );

        List<string> args = Arguments(parity);

        if (dryRun)
        {
            args.Add("--dry-run");
        }

        await using StringWriter error = new();
        int status = await new PodmanWriteCommandRunner(podman).RunAsync(
            args: args,
            error: error,
            cancellationToken: cancellationToken
        );

        return (
            status,
            error.ToString(),
            [.. output.ToArray(), .. errors.ToArray()],
            await PodmanParityStub.CallsAsync(directory: directory, cancellationToken: cancellationToken)
        );
    }
}
