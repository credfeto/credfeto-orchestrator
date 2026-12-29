using System;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The coreutils steps done in this process (slice 129 of 141 of #252): mktemp, rm -f, mkdir -p, touch, cat and sleep
[SupportedOSPlatform("linux")]
public sealed class LocalStepsTests : TestBase, IDisposable
{
    private readonly string _directory;

    public LocalStepsTests()
    {
        this._directory = Path.Combine(AppContext.BaseDirectory, "s129-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._directory);
    }

    public void Dispose()
    {
        Directory.Delete(path: this._directory, recursive: true);
    }

    // mktemp --suffix=.json: a new empty file only its owner may read and write, named as mktemp names it
    [Fact]
    public void ATemporaryFileIsNewEmptyAndPrivate()
    {
        byte[]? made = LocalSteps.MakeTemporaryFile(environment: [this.TemporaryDirectory()], suffix: ".json");

        Assert.NotNull(made);
        string path = Encoding.UTF8.GetString(made);
        Assert.Equal(expected: this._directory, actual: Path.GetDirectoryName(path));
        Assert.Matches(expectedRegexPattern: "^tmp\\.[A-Za-z0-9]{10}\\.json$", actualString: Path.GetFileName(path));
        Assert.Empty(File.ReadAllBytes(path));
        Assert.Equal(expected: UnixFileMode.UserRead | UnixFileMode.UserWrite, actual: File.GetUnixFileMode(path));
    }

    [Fact]
    public void EachTemporaryFileIsANewOne()
    {
        byte[]? first = LocalSteps.MakeTemporaryFile(environment: [this.TemporaryDirectory()], suffix: string.Empty);
        byte[]? second = LocalSteps.MakeTemporaryFile(environment: [this.TemporaryDirectory()], suffix: string.Empty);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.False(condition: first.AsSpan().SequenceEqual(second), userMessage: "another name");
    }

    // mktemp -d: a new directory only its owner may use
    [Fact]
    public void ATemporaryDirectoryIsPrivate()
    {
        byte[]? made = LocalSteps.MakeTemporary(
            directory: Encoding.UTF8.GetBytes(this._directory),
            suffix: ".d",
            directoryWanted: true
        );

        Assert.NotNull(made);
        string path = Encoding.UTF8.GetString(made);
        Assert.True(condition: Directory.Exists(path), userMessage: "made");
        Assert.EndsWith(expectedEndString: ".d", actualString: path, comparisonType: StringComparison.Ordinal);
        Assert.Equal(
            expected: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            actual: File.GetUnixFileMode(path)
        );
    }

    // A directory a file cannot be made in: no file
    [Fact]
    public void NoTemporaryFileWhereNoneCanBeMade()
    {
        string missing = Path.Combine(this._directory, "missing");

        Assert.Null(
            LocalSteps.MakeTemporary(directory: Encoding.UTF8.GetBytes(missing), suffix: ".x", directoryWanted: false)
        );
    }

    // rm -f: a file removed; nothing there is no failure; a directory is left alone
    [Fact]
    public void RemoveTakesAFileAndLeavesADirectory()
    {
        string file = Path.Combine(this._directory, "f");
        File.WriteAllBytes(path: file, bytes: [1]);
        string folder = Path.Combine(this._directory, "d");
        Directory.CreateDirectory(folder);

        Assert.True(condition: LocalSteps.Remove(Encoding.UTF8.GetBytes(file)), userMessage: "file");
        Assert.False(condition: File.Exists(file), userMessage: "gone");
        Assert.True(condition: LocalSteps.Remove(Encoding.UTF8.GetBytes(file)), userMessage: "nothing there");
        Assert.False(condition: LocalSteps.Remove(Encoding.UTF8.GetBytes(folder)), userMessage: "directory");
        Assert.True(condition: Directory.Exists(folder), userMessage: "kept");
    }

    // mkdir -p: the parents made too; one already there is fine; a file in the way is not
    [Fact]
    public void MakeDirectoryParentsMakesEveryPart()
    {
        string deep = Path.Combine(this._directory, "a", "b", "c");
        string file = Path.Combine(this._directory, "file");
        File.WriteAllBytes(path: file, bytes: []);

        Assert.True(condition: LocalSteps.MakeDirectoryParents(Encoding.UTF8.GetBytes(deep)), userMessage: "made");
        Assert.True(condition: Directory.Exists(deep), userMessage: "there");
        Assert.True(condition: LocalSteps.MakeDirectoryParents(Encoding.UTF8.GetBytes(deep)), userMessage: "again");
        Assert.False(condition: LocalSteps.MakeDirectoryParents(Encoding.UTF8.GetBytes(file)), userMessage: "file");
    }

    // touch: a new empty file, or an old one's time set to now
    [Fact]
    public void TouchMakesAFileOrSetsItsTime()
    {
        string file = Path.Combine(this._directory, "marker");

        Assert.True(condition: LocalSteps.Touch(Encoding.UTF8.GetBytes(file)), userMessage: "made");
        Assert.Empty(File.ReadAllBytes(file));

        DateTime old = new(year: 2000, month: 1, day: 1, hour: 0, minute: 0, second: 0, kind: DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path: file, lastWriteTimeUtc: old);
        Assert.True(condition: LocalSteps.Touch(Encoding.UTF8.GetBytes(file)), userMessage: "touched");
        Assert.True(condition: File.GetLastWriteTimeUtc(file) > old, userMessage: "newer");
        Assert.False(
            condition: LocalSteps.Touch(Encoding.UTF8.GetBytes(Path.Combine(this._directory, "no", "file"))),
            userMessage: "no parent"
        );
    }

    // $(cat file 2>/dev/null): NULs and the trailing newlines dropped; nothing for a file that is not there
    [Fact]
    public async Task ReadTextIsWhatACommandSubstitutionKeepsAsync()
    {
        string file = Path.Combine(this._directory, "text");
        await File.WriteAllBytesAsync(
            path: file,
            bytes: "a\0b\n\nc\n\n"u8.ToArray(),
            cancellationToken: this.CancellationToken()
        );

        byte[] text = await LocalSteps.ReadTextAsync(
            path: Encoding.UTF8.GetBytes(file),
            cancellationToken: this.CancellationToken()
        );
        byte[] none = await LocalSteps.ReadTextAsync(
            path: Encoding.UTF8.GetBytes(Path.Combine(this._directory, "none")),
            cancellationToken: this.CancellationToken()
        );
        byte[] directory = await LocalSteps.ReadTextAsync(
            path: Encoding.UTF8.GetBytes(this._directory),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: "ab\n\nc", actual: Encoding.UTF8.GetString(text));
        Assert.Empty(none);
        Assert.Empty(directory);
    }

    // sleep: nothing for none or for what is not a plain number, else the seconds asked for on the clock given
    [Fact]
    public async Task PauseWaitsTheSecondsAskedForOnTheClockAsync()
    {
        FakeTimeProvider time = new();

        // The clock has not moved, so these end only because they do not wait
        await LocalSteps.PauseAsync(seconds: 0, timeProvider: time, cancellationToken: this.CancellationToken());
        await LocalSteps.PauseAsync(
            seconds: "x"u8.ToArray(),
            timeProvider: time,
            cancellationToken: this.CancellationToken()
        );
        Task two = LocalSteps
            .PauseAsync(seconds: "2"u8.ToArray(), timeProvider: time, cancellationToken: this.CancellationToken())
            .AsTask();

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(condition: two.IsCompleted, userMessage: "still waiting after a second");
        time.Advance(TimeSpan.FromSeconds(1));
        await two;
    }

    // A cancelled tick ends the wait rather than sleeping it out
    [Fact]
    public async Task CancellingEndsThePauseAsync()
    {
        FakeTimeProvider time = new();
        using CancellationTokenSource cancellation = new();

        Task pause = LocalSteps
            .PauseAsync(seconds: 60, timeProvider: time, cancellationToken: cancellation.Token)
            .AsTask();
        await cancellation.CancelAsync();
        bool cancelled = false;

        try
        {
            await pause;
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        Assert.True(condition: cancelled, userMessage: "the wait ended when cancelled");
    }

    private ReadOnlyMemory<byte> TemporaryDirectory()
    {
        return Encoding.UTF8.GetBytes("TMPDIR=" + this._directory);
    }
}
