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
// streams to stderr, or hid them; create_secret left them as they were), make the same podman calls and, for
// create_secret, hand podman the same secret on stdin, or refuse the cases marked "refuses"; asked with --dry-run, it
// must log the case's dry_run line and call no podman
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
        bool keepsStreams = IsCreateSecret(parity);

        if (!keepsStreams)
        {
            Assert.Equal(expected: string.Empty, actual: parity.Stdout);
        }

        (int status, string error, PodmanWritesStreams streams, IReadOnlyList<string> calls) = await this.RunAsync(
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

        byte[] expected = keepsStreams
            ? [.. PrintfEscapes.Decode(parity.Stdout), .. "|"u8, .. PrintfEscapes.Decode(parity.Stderr)]
            : PrintfEscapes.Decode(parity.Stderr);
        byte[] actual = keepsStreams
            ? [.. streams.Output, .. "|"u8, .. streams.Errors]
            : [.. streams.Output, .. streams.Errors];
        Assert.Equal(
            expected: Describe(name: name, status: parity.Status, output: expected),
            actual: Describe(name: name, status: status, output: actual)
        );
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: parity.Calls, actual: calls);
        Assert.Equal(
            expected: Convert.ToHexString(PrintfEscapes.Decode(parity.StdinRead)),
            actual: Convert.ToHexString(streams.StdinRead)
        );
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

        (int status, string error, PodmanWritesStreams streams, IReadOnlyList<string> calls) = await this.RunAsync(
            parity: parity,
            dryRun: true,
            cancellationToken: cancellationToken
        );

        Assert.Empty(calls);
        Assert.Empty(streams.Output);
        Assert.Empty(streams.Errors);
        Assert.Empty(streams.StdinRead);

        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
        {
            Assert.Equal(expected: PodmanWriteCommandRunner.Refused, actual: status);

            return;
        }

        Assert.Equal(expected: name + ": " + parity.DryRun + "\n", actual: name + ": " + error);
        Assert.Equal(expected: 0, actual: status);
    }

    private static bool IsCreateSecret(PodmanWritesParityCase parity)
    {
        return StringComparer.Ordinal.Equals(x: parity.Function, y: "create_secret");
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

        if (IsCreateSecret(parity))
        {
            return ["podman", "create-secret", "--name", argument];
        }

        if (StringComparer.Ordinal.Equals(x: parity.Function, y: "remove_podman_secrets"))
        {
            List<string> args = ["podman", "remove-secrets"];

            foreach (string name in parity.Names)
            {
                args.Add("--name");
                args.Add(Encoding.UTF8.GetString(PrintfEscapes.Decode(name)));
            }

            return args;
        }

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

    // Runs the case's write through the command runner, with podman's stdout and stderr copied to two streams (the
    // stand-in prints its stdout before its stderr, as the recorded stderr holds them when bash sent both there), and
    // create_secret's input given to podman as its stdin
    private async Task<(int Status, string Error, PodmanWritesStreams Streams, IReadOnlyList<string> Calls)> RunAsync(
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
        await using MemoryStream input = new(PrintfEscapes.Decode(parity.Input));
        Dictionary<string, string?> environment = new(StringComparer.Ordinal) { ["PODMAN_PARITY_DIR"] = directory };
        PodmanProcessRunner podman = IsCreateSecret(parity)
            ? new(
                executable: this._stub.Executable,
                workingDirectory: directory,
                environment: environment,
                output: output,
                errors: errors,
                input: input
            )
            : new(
                executable: this._stub.Executable,
                workingDirectory: directory,
                environment: environment,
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

        string stdinFile = Path.Combine(path1: directory, path2: "stdin");
        byte[] stdinRead = File.Exists(stdinFile)
            ? await File.ReadAllBytesAsync(path: stdinFile, cancellationToken: cancellationToken)
            : [];

        return (
            status,
            error.ToString(),
            new PodmanWritesStreams(Output: output.ToArray(), Errors: errors.ToArray(), StdinRead: stdinRead),
            await PodmanParityStub.CallsAsync(directory: directory, cancellationToken: cancellationToken)
        );
    }
}
