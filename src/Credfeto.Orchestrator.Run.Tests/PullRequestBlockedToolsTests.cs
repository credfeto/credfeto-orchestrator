using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The Blocked step's commands run as real processes (slice 120 of ~127): "command < /dev/null", the "$(...)" read and
// the "left 2>/dev/null | right" pipeline, and the checks of a real child's standard files, umask and cgroup
[SupportedOSPlatform("linux")]
public sealed class PullRequestBlockedToolsTests : TestBase
{
    private static readonly byte[] Shell = "/bin/sh"u8.ToArray();

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> Environment = ["PATH=/usr/bin:/bin"u8.ToArray()];

    [Fact]
    public async Task ACommandFromNullReadsDevNullAndGivesItsStatusAsync()
    {
        string directory = NewDirectory();

        try
        {
            string file = Path.Combine(directory, "stdin");

            int status = new PullRequestBlockedTools(0).RunFromNull(
                path: Shell,
                arguments: Arguments("readlink /proc/self/fd/0 > \"$1\"; exit 4", file),
                environment: Environment
            );

            Assert.Equal(expected: 4, actual: status);
            Assert.Equal(
                expected: "/dev/null\n",
                actual: await File.ReadAllTextAsync(path: file, cancellationToken: this.CancellationToken())
            );
        }
        finally
        {
            System.IO.Directory.Delete(path: directory, recursive: true);
        }
    }

    [Fact]
    public static void AReadFromNullCapturesStdoutWithStdinDevNull()
    {
        ChildOutput output = new PullRequestBlockedTools(0).ReadFromNull(
            path: Shell,
            arguments: Arguments("readlink /proc/self/fd/0; exit 1"),
            environment: Environment
        );

        Assert.Equal(expected: 1, actual: output.Status);
        Assert.Equal(expected: "/dev/null\n", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    // grep -q's status is the pipeline's, whatever the left side's
    [Theory]
    [InlineData("false\n", 0)]
    [InlineData("false", 0)]
    [InlineData("true\n", 1)]
    [InlineData("falsey\n", 1)]
    [InlineData("", 1)]
    public static void ThePipelinesStatusIsGrepsWhateverTheLeftSidesIs(string printed, int expected)
    {
        int status = new PullRequestBlockedTools(0).Pipeline(
            left: Shell,
            leftArguments: Arguments("printf '%s' \"$1\"; exit 5", printed),
            leftEnvironment: Environment,
            right: Shell,
            rightArguments: Arguments("exec grep -q '^false$'"),
            rightEnvironment: Environment
        );

        Assert.Equal(expected: expected, actual: status);
    }

    // A left side bash did not find: the right side reads the end at once
    [Fact]
    public static void WithoutALeftSideTheRightSideReadsTheEnd()
    {
        int status = new PullRequestBlockedTools(0).Pipeline(
            left: null,
            leftArguments: [],
            leftEnvironment: Environment,
            right: Shell,
            rightArguments: Arguments("if read -r line; then exit 9; fi; exit 3"),
            rightEnvironment: Environment
        );

        Assert.Equal(expected: 3, actual: status);
    }

    [Fact]
    public async Task TheLeftSidesStderrIsDevNullAndTheRightSidesStdinThePipeAsync()
    {
        string directory = NewDirectory();

        try
        {
            string left = Path.Combine(directory, "left");
            string right = Path.Combine(directory, "right");

            _ = new PullRequestBlockedTools(0).Pipeline(
                left: Shell,
                leftArguments: Arguments("readlink /proc/$$/fd/2 > \"$1\"; readlink /proc/$$/fd/0 >> \"$1\"", left),
                leftEnvironment: Environment,
                right: Shell,
                rightArguments: Arguments("readlink /proc/$$/fd/0 > \"$1\"; cat > /dev/null", right),
                rightEnvironment: Environment
            );

            string[] leftSays = await File.ReadAllLinesAsync(path: left, cancellationToken: this.CancellationToken());
            Assert.Equal(expected: "/dev/null", actual: leftSays[0]);
            Assert.Equal(expected: new FileInfo("/proc/self/fd/0").LinkTarget, actual: leftSays[1]);
            Assert.StartsWith(
                expectedStartString: "pipe:",
                actualString: await File.ReadAllTextAsync(path: right, cancellationToken: this.CancellationToken()),
                comparisonType: StringComparison.Ordinal
            );
        }
        finally
        {
            System.IO.Directory.Delete(path: directory, recursive: true);
        }
    }

    // grep -q ends at the first match while the left side still writes: neither is left waiting
    [Fact]
    public static void ALeftSideWritingMoreThanTheRightSideReadsEnds()
    {
        int status = new PullRequestBlockedTools(0).Pipeline(
            left: Shell,
            leftArguments: Arguments("exec yes false"),
            leftEnvironment: Environment,
            right: Shell,
            rightArguments: Arguments("exec grep -q '^false$'"),
            rightEnvironment: Environment
        );

        Assert.Equal(expected: 0, actual: status);
    }

    [Fact]
    public static void AChildWithThisProcesssStandardFilesHasTheSame()
    {
        using Process same = Sleeper(redirect: false);
        using Process other = Sleeper(redirect: true);

        try
        {
            PullRequestBlockedTools tools = new(0);

            Assert.True(condition: tools.SameStandardFiles(same.Id), userMessage: "inherited");
            Assert.False(condition: tools.SameStandardFiles(other.Id), userMessage: "stdin redirected");
            Assert.True(condition: tools.SameSettings(same.Id), userMessage: "umask and cgroup inherited");
        }
        finally
        {
            same.Kill();
            other.Kill();
            same.WaitForExit();
            other.WaitForExit();
        }
    }

    [Fact]
    public async Task AChildWithAnotherUmaskDiffersAsync()
    {
        string[] lines = await File.ReadAllLinesAsync(
            path: "/proc/self/status",
            cancellationToken: this.CancellationToken()
        );
        string own = lines.Single(static l => l.StartsWith("Umask:", StringComparison.Ordinal));
        string mask = own.EndsWith("0000", StringComparison.Ordinal) ? "077" : "0";
        using Process child = Process.Start(
            new ProcessStartInfo(fileName: "/bin/sh", arguments: ["-c", "umask " + mask + "; exec sleep 30"])
            {
                UseShellExecute = false,
            }
        )!;

        try
        {
            string command = "/proc/" + child.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int waited = 0;

            while (waited < 200 && !await this.RunsSleepAsync(command + "/cmdline"))
            {
                await Task.Delay(millisecondsDelay: 50, cancellationToken: this.CancellationToken());
                ++waited;
            }

            Assert.True(condition: waited < 200, userMessage: "sleep started");
            Assert.False(
                condition: new PullRequestBlockedTools(0).SameSettings(child.Id),
                userMessage: "umask " + mask
            );
        }
        finally
        {
            child.Kill();
            await child.WaitForExitAsync(this.CancellationToken());
        }
    }

    private async Task<bool> RunsSleepAsync(string commandLine)
    {
        string text = await File.ReadAllTextAsync(path: commandLine, cancellationToken: this.CancellationToken());

        return text.StartsWith("sleep", StringComparison.Ordinal);
    }

    private static Process Sleeper(bool redirect)
    {
        return Process.Start(
            new ProcessStartInfo(fileName: "/bin/sleep", arguments: ["30"])
            {
                UseShellExecute = false,
                RedirectStandardInput = redirect,
            }
        )!;
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Arguments(string script, params string[] values)
    {
        return
        [
            "sh"u8.ToArray(),
            "-c"u8.ToArray(),
            Encoding.UTF8.GetBytes(script),
            "sh"u8.ToArray(),
            .. values.Select(static v => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(v)),
        ];
    }

    private static string NewDirectory()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s120-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);

        return directory;
    }
}
