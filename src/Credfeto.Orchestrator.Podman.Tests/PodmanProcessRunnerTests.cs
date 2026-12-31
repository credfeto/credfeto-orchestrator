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

// Runs a script standing in for podman, in a throwaway directory next to the tests (a temporary directory may not let
// a script run)
[SupportedOSPlatform("linux")]
public sealed class PodmanProcessRunnerTests : TestBase, IDisposable
{
    private const string SCRIPT = """
        #!/usr/bin/env bash
        printf '[%s]\n' "$@"
        printf 'in %s\n' "$(basename "$(pwd)")"
        printf 'value %s\n' "${PODMAN_RUNNER_VALUE-unset}"
        printf 'removed %s\n' "${PODMAN_RUNNER_REMOVED-unset}"
        printf 'stand-in stderr\n' >&2
        exit "${PODMAN_RUNNER_STATUS:-0}"
        """;

    private readonly string _directory = Path.Combine(
        path1: AppContext.BaseDirectory,
        path2: "podman-runner-" + Guid.NewGuid().ToString("N")
    );

    public PodmanProcessRunnerTests()
    {
        Directory.CreateDirectory(this._directory);
    }

    public void Dispose()
    {
        Directory.Delete(path: this._directory, recursive: true);
    }

    [Fact]
    public async Task StdoutAndTheExitStatusComeBackWithEachArgumentWholeAsync()
    {
        PodmanProcessRunner podman = await this.RunnerAsync(
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["PODMAN_RUNNER_STATUS"] = "3" }
        );

        PodmanResult result = await podman.RunAsync(
            arguments: ["inspect", "a name", ""],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 3, actual: result.ExitCode);
        Assert.Equal(
            expected: "[inspect]\n[a name]\n[]\nin "
                + Path.GetFileName(this._directory)
                + "\nvalue unset\nremoved unset\n",
            actual: Encoding.UTF8.GetString(result.Output.Span)
        );
    }

    [Fact]
    public async Task TheEnvironmentIsSetAndRemovedOnTopOfThisProcessesAsync()
    {
        Environment.SetEnvironmentVariable(variable: "PODMAN_RUNNER_REMOVED", value: "inherited");

        try
        {
            PodmanProcessRunner podman = await this.RunnerAsync(
                new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["PODMAN_RUNNER_VALUE"] = "from the environment",
                    ["PODMAN_RUNNER_REMOVED"] = null,
                }
            );

            PodmanResult result = await podman.RunAsync(arguments: [], cancellationToken: this.CancellationToken());

            Assert.Equal(expected: 0, actual: result.ExitCode);
            Assert.EndsWith(
                expectedEndString: "value from the environment\nremoved unset\n",
                actualString: Encoding.UTF8.GetString(result.Output.Span),
                comparisonType: StringComparison.Ordinal
            );
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable: "PODMAN_RUNNER_REMOVED", value: null);
        }
    }

    [Fact]
    public Task APodmanThatCannotBeStartedFailsAsync()
    {
        PodmanProcessRunner podman = new(
            executable: Path.Combine(path1: this._directory, path2: "no-such-podman"),
            workingDirectory: this._directory,
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            discardErrors: true
        );

        return Assert.ThrowsAsync<PodmanException>(() =>
            podman.RunAsync(arguments: ["version"], cancellationToken: this.CancellationToken()).AsTask()
        );
    }

    [Fact]
    public async Task ACancelledRunStopsAsync()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        PodmanProcessRunner podman = await this.RunnerAsync(new Dictionary<string, string?>(StringComparer.Ordinal));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            podman.RunAsync(arguments: ["version"], cancellationToken: cancelled.Token).AsTask()
        );
    }

    [Fact]
    public async Task AWritesPodmanReadsTheGivenInputAsItsStdinAsync()
    {
        string script = await this.ScriptAsync(
            name: "reads-stdin",
            body: "#!/usr/bin/env bash\nprintf '[%s]' \"$*\"\nod -An -tx1 | tr -d ' \\n'\nprintf 'err\\n' >&2\nexit 1\n"
        );
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        await using MemoryStream input = new([0x61, 0x0a, 0x00, 0xff, 0x62]);
        PodmanProcessRunner podman = new(
            executable: script,
            workingDirectory: this._directory,
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            output: output,
            errors: errors,
            input: input
        );

        int status = await podman.WriteAsync(
            arguments: ["secret", "create", "s", "-"],
            hideOutput: false,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "[secret create s -]610a00ff62", actual: Encoding.UTF8.GetString(output.ToArray()));
        Assert.Equal(expected: "err\n", actual: Encoding.UTF8.GetString(errors.ToArray()));
    }

    [Fact]
    public async Task AWritesPodmanThatStopsWithoutReadingItsInputStillGivesItsStatusAsync()
    {
        string script = await this.ScriptAsync(name: "ignores-stdin", body: "#!/usr/bin/env bash\nexec 0<&-\nexit 3\n");
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        await using MemoryStream input = new(new byte[1024 * 1024]);
        PodmanProcessRunner podman = new(
            executable: script,
            workingDirectory: this._directory,
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            output: output,
            errors: errors,
            input: input
        );

        int status = await podman.WriteAsync(
            arguments: ["secret", "create", "s", "-"],
            hideOutput: true,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 3, actual: status);
    }

    // A command run in the tick's own process: a read's podman gets the command's stdin bytes, its stdout is the
    // answer and its stderr goes to the command's
    [Fact]
    public async Task ACommandsReadGivesPodmanTheCommandsInputAndErrorsAsync()
    {
        string script = await this.ScriptAsync(
            name: "reads-command-stdin",
            body: "#!/usr/bin/env bash\nprintf '[%s]' \"$*\"\nod -An -tx1 | tr -d ' \\n'\nprintf 'err\\n' >&2\nexit 2\n"
        );
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        PodmanProcessRunner podman = new(
            executable: script,
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            output: output,
            errors: errors,
            standardInput: new byte[] { 0x61, 0x00, 0xff }
        );

        PodmanResult result = await podman.RunAsync(
            arguments: ["inspect", "x"],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 2, actual: result.ExitCode);
        Assert.Equal(expected: "[inspect x]6100ff", actual: Encoding.UTF8.GetString(result.Output.Span));
        Assert.Equal(expected: "err\n", actual: Encoding.UTF8.GetString(errors.ToArray()));
        Assert.Equal(expected: 0, actual: output.Length);
    }

    // A command run in the tick's own process with this process's stdin: a read's podman still has its stderr copied
    // to the command's
    [Fact]
    public async Task ACommandsReadWithInheritedInputCopiesPodmansErrorsAsync()
    {
        string script = await this.ScriptAsync(
            name: "reads-inherited-stdin",
            body: "#!/usr/bin/env bash\nprintf '[%s]' \"$*\"\nprintf 'err\\n' >&2\nexit 2\n"
        );
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        PodmanProcessRunner podman = new(
            executable: script,
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            output: output,
            errors: errors,
            standardInput: null
        );

        PodmanResult result = await podman.RunAsync(
            arguments: ["inspect", "x"],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 2, actual: result.ExitCode);
        Assert.Equal(expected: "[inspect x]", actual: Encoding.UTF8.GetString(result.Output.Span));
        Assert.Equal(expected: "err\n", actual: Encoding.UTF8.GetString(errors.ToArray()));
        Assert.Equal(expected: 0, actual: output.Length);
    }

    // A command run in the tick's own process: a write's podman gets the command's stdin bytes, and its stdout and
    // stderr are copied to the command's
    [Fact]
    public async Task ACommandsWriteGivesPodmanTheCommandsInputAsync()
    {
        string script = await this.ScriptAsync(
            name: "writes-command-stdin",
            body: "#!/usr/bin/env bash\nprintf '[%s]' \"$*\"\nod -An -tx1 | tr -d ' \\n'\nprintf 'err\\n' >&2\nexit 1\n"
        );
        await using MemoryStream output = new();
        await using MemoryStream errors = new();
        PodmanProcessRunner podman = new(
            executable: script,
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            output: output,
            errors: errors,
            standardInput: "b\n"u8.ToArray()
        );

        int status = await podman.WriteAsync(
            arguments: ["rm", "-f", "c"],
            hideOutput: false,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "[rm -f c]620a", actual: Encoding.UTF8.GetString(output.ToArray()));
        Assert.Equal(expected: "err\n", actual: Encoding.UTF8.GetString(errors.ToArray()));
    }

    private async Task<string> ScriptAsync(string name, string body)
    {
        string script = Path.Combine(path1: this._directory, path2: name);
        await File.WriteAllTextAsync(path: script, contents: body, cancellationToken: this.CancellationToken());
        File.SetUnixFileMode(
            path: script,
            mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );

        return script;
    }

    private async Task<PodmanProcessRunner> RunnerAsync(IReadOnlyDictionary<string, string?> environment)
    {
        string script = Path.Combine(path1: this._directory, path2: "podman");
        await File.WriteAllTextAsync(
            path: script,
            contents: SCRIPT + "\n",
            cancellationToken: this.CancellationToken()
        );
        File.SetUnixFileMode(
            path: script,
            mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );

        return new(
            executable: script,
            workingDirectory: this._directory,
            environment: environment,
            discardErrors: true
        );
    }
}
