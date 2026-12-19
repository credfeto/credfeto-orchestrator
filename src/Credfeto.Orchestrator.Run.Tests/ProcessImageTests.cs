using System;
using System.Globalization;
using System.IO;
using System.Linq;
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
