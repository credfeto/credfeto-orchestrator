using System;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The coreutils steps done in this process (slice 129 of 141 of #252): mktemp, rm -f, mkdir -p, touch, cat and date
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
    public void ReadTextIsWhatACommandSubstitutionKeeps()
    {
        string file = Path.Combine(this._directory, "text");
        File.WriteAllBytes(path: file, bytes: "a\0b\n\nc\n\n"u8.ToArray());

        byte[] text = LocalSteps.ReadText(Encoding.UTF8.GetBytes(file));

        Assert.Equal(expected: "ab\n\nc", actual: Encoding.UTF8.GetString(text));
        Assert.Empty(LocalSteps.ReadText(Encoding.UTF8.GetBytes(Path.Combine(this._directory, "none"))));
    }

    // date +%s: the clock's seconds since the epoch
    [Fact]
    public static void NowIsTheClocksSeconds()
    {
        long before = TimeProvider.System.GetUtcNow().ToUnixTimeSeconds();
        long now = LocalSteps.Now();

        Assert.InRange(actual: now, low: before, high: TimeProvider.System.GetUtcNow().ToUnixTimeSeconds());
    }

    // sleep: no time for none, else at least the seconds asked for
    [Fact]
    public static void PauseSleepsTheSecondsAskedFor()
    {
        DateTimeOffset started = TimeProvider.System.GetUtcNow();
        LocalSteps.Pause(0);
        LocalSteps.Pause("x"u8);
        TimeSpan none = TimeProvider.System.GetUtcNow() - started;

        LocalSteps.Pause("1"u8);
        TimeSpan one = TimeProvider.System.GetUtcNow() - started;

        Assert.True(condition: none < TimeSpan.FromSeconds(1), userMessage: "no sleep");
        Assert.True(condition: one >= TimeSpan.FromSeconds(1), userMessage: "slept");
    }

    private ReadOnlyMemory<byte> TemporaryDirectory()
    {
        return Encoding.UTF8.GetBytes("TMPDIR=" + this._directory);
    }
}
