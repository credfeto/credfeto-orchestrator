using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The real libc calls, on the test host itself: only Restore with the state the host already has, so nothing changes
[SupportedOSPlatform("linux")]
public sealed class ProcessImageTests : TestBase, IDisposable
{
    private readonly string _directory;

    public ProcessImageTests()
    {
        this._directory = Path.Combine(AppContext.BaseDirectory, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._directory);
    }

    public void Dispose()
    {
        Directory.Delete(path: this._directory, recursive: true);
    }

    [Fact]
    public async Task AnExecutableFileCanBeRunAsync()
    {
        string file = await this.FileAsync(
            "script",
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );

        Assert.Null(new ProcessImage().CannotRun(Encoding.UTF8.GetBytes(file)));
    }

    [Fact]
    public async Task AFileThatIsNotExecutableCannotBeRunAsync()
    {
        string file = await this.FileAsync("plain", UnixFileMode.UserRead | UnixFileMode.UserWrite);

        Assert.StartsWith(
            expectedStartString: "cannot be read and run (errno ",
            actualString: new ProcessImage().CannotRun(Encoding.UTF8.GetBytes(file)),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void ADirectoryCannotBeRun()
    {
        Assert.Equal(
            expected: "is a directory",
            actual: new ProcessImage().CannotRun(Encoding.UTF8.GetBytes(this._directory))
        );
    }

    [Fact]
    public void AMissingFileCannotBeRun()
    {
        Assert.NotNull(new ProcessImage().CannotRun(Encoding.UTF8.GetBytes(Path.Combine(this._directory, "none"))));
    }

    // Spawn (slice 117 of ~123): the child gets the environment execv would pass on, setenv's entries included
    [Fact]
    public void AChildGetsTheEnvironmentAndItsExitStatusIsReturned()
    {
        ProcessImage process = new();
        string name = "S117_CHILD_" + Guid.NewGuid().ToString("N");
        Assert.Null(process.SetVariable(name: name, value: "seven"u8));

        try
        {
            int pid = process.Spawn(
                path: "/bin/sh"u8,
                arguments: Arguments("sh", "-c", $"[ \"${{{name}}}\" = seven ] && exit 7; exit 1"),
                blockedSignals: 0
            );

            Assert.True(condition: pid > 0, userMessage: "the child started");

            int status = process.WaitForwarding(pid: pid, forward: 0, loop: null);

            Assert.Equal(expected: 7 << 8, actual: status);
            Assert.Equal(expected: 7, actual: process.EndAs(status));
        }
        finally
        {
            Assert.Null(process.UnsetVariable(name));
        }
    }

    [Fact]
    public void AMissingProgramIsNotStarted()
    {
        int pid = new ProcessImage().Spawn(
            path: Encoding.UTF8.GetBytes(Path.Combine(this._directory, "none")),
            arguments: Arguments("none"),
            blockedSignals: 0
        );

        Assert.Equal(expected: -2, actual: pid);
    }

    // The child's own SigBlk line, written by grep (the shell only redirects and execs it), so a failure shows the mask
    [Fact]
    public void TheBlockedSetIsTheChildsMask()
    {
        ProcessImage process = new();
        string file = Path.Combine(this._directory, "sigblk");
        int pid = process.Spawn(
            path: "/bin/sh"u8,
            arguments: Arguments("sh", "-c", "exec grep '^SigBlk:' /proc/self/status > \"$1\"", "sh", file),
            blockedSignals: 0x202
        );

        Assert.Equal(expected: 0, actual: process.WaitForwarding(pid: pid, forward: 0, loop: null));
        Assert.Equal(expected: "SigBlk:\t0000000000000202\n", actual: File.ReadAllText(file));
    }

    // The test host's own handlers for the signals the forwarding test sends it, kept for the life of the process: a
    // signal the child sends before WaitForwarding registers, or that the runtime dispatches only after it has
    // unregistered, is then dropped rather than ending the test host
    private static readonly Dictionary<int, PosixSignalRegistration> Kept = [];

    private static readonly Lock KeptGate = new();

    private static void Keep(int signal)
    {
        lock (KeptGate)
        {
            if (!Kept.ContainsKey(signal))
            {
                Kept[signal] = PosixSignalRegistration.Create(signal: (PosixSignal)signal, handler: static context =>
                    context.Cancel = true
                );
            }
        }
    }

    // A signal sent to this process while it waits reaches the child instead (USR2, and some of the signals the
    // runtime has no name for).
    [Theory]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(26)]
    [InlineData(30)]
    [InlineData(31)]
    public static void ASignalSentWhileWaitingIsSentOnToTheChild(int signal)
    {
        Keep(signal);
        ProcessImage process = new();
        string number = signal.ToString(CultureInfo.InvariantCulture);
        int pid = process.Spawn(
            path: "/bin/sh"u8,
            arguments: Arguments(
                "sh",
                "-c",
                "trap 'exit 42' "
                    + number
                    + "; n=0; "
                    + "while [ $n -lt 200 ]; do kill -"
                    + number
                    + " $PPID; sleep 0.05; n=$((n+1)); done; exit 1"
            ),
            blockedSignals: 0
        );

        int status = process.WaitForwarding(pid: pid, forward: 1UL << (signal - 1), loop: null);

        Assert.Equal(expected: 42 << 8, actual: status);
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Arguments(params string[] arguments)
    {
        return [.. arguments.Select(argument => new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(argument)))];
    }

    [Fact]
    public async Task TheHardLimitIsTheKernelsAsync()
    {
        (_, ulong hard) = await LimitsAsync(this.CancellationToken());

        Assert.Equal(expected: hard, actual: new ProcessImage().OpenFilesHardLimit());
    }

    [Fact]
    public async Task RestoringTheStateTheProcessHasChangesNothingAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        string ignored = await StatusAsync(
            file: "/proc/self/status",
            key: "SigIgn:",
            cancellationToken: cancellationToken
        );
        (ulong soft, ulong hard) = await LimitsAsync(cancellationToken);

        // The read and the restore run on one thread, so the blocked set read is the one restored
        string blocked = ReadBlocked();
        string? failed = new ProcessImage().Restore(
            ignoredSignals: Hex(ignored),
            blockedSignals: Hex(blocked),
            openFiles: soft
        );
        string blockedAfter = ReadBlocked();

        Assert.Null(failed);
        Assert.Equal(expected: blocked, actual: blockedAfter);
        Assert.Equal(
            expected: ignored,
            actual: await StatusAsync(file: "/proc/self/status", key: "SigIgn:", cancellationToken: cancellationToken)
        );
        Assert.Equal(expected: (soft, hard), actual: await LimitsAsync(cancellationToken));
    }

    private async Task<string> FileAsync(string name, UnixFileMode mode)
    {
        string file = Path.Combine(this._directory, name);
        await System.IO.File.WriteAllTextAsync(
            path: file,
            contents: "#!/bin/sh\n",
            cancellationToken: this.CancellationToken()
        );
        System.IO.File.SetUnixFileMode(path: file, mode: mode);

        return file;
    }

    // Synchronous on purpose: an await could move the test to another thread, whose blocked set may differ
    private static string ReadBlocked()
    {
        string line = System
            .IO.File.ReadLines("/proc/thread-self/status")
            .Single(static line => line.StartsWith(value: "SigBlk:", comparisonType: StringComparison.Ordinal));

        return line["SigBlk:".Length..].Trim();
    }

    private static ulong Hex(string text)
    {
        return ulong.Parse(s: text, style: NumberStyles.AllowHexSpecifier, provider: CultureInfo.InvariantCulture);
    }

    private static async Task<string> StatusAsync(string file, string key, CancellationToken cancellationToken)
    {
        string[] lines = await System.IO.File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);

        return lines
            .Single(line => line.StartsWith(value: key, comparisonType: StringComparison.Ordinal))[key.Length..]
            .Trim();
    }

    private static async Task<(ulong Soft, ulong Hard)> LimitsAsync(CancellationToken cancellationToken)
    {
        string[] lines = await System.IO.File.ReadAllLinesAsync(
            path: "/proc/self/limits",
            cancellationToken: cancellationToken
        );
        string[] fields = lines
            .Single(static line => line.StartsWith(value: "Max open files", comparisonType: StringComparison.Ordinal))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return (Parse(fields[3]), Parse(fields[4]));
    }

    private static ulong Parse(string text)
    {
        return StringComparer.Ordinal.Equals(x: text, y: "unlimited")
            ? ulong.MaxValue
            : ulong.Parse(text, CultureInfo.InvariantCulture);
    }
}
