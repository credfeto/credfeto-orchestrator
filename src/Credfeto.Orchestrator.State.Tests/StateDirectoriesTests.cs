using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// The per-item state directories the parity fixtures cannot hold: root-owned directories (through links to / and
// /usr), PR directories the fixture's listing could not read, FIFOs, and the arguments the tool refuses because the
// lib never passes them
[SupportedOSPlatform("linux")]
[Collection(UmaskSerial.Name)]
public sealed class StateDirectoriesTests : TestBase, IDisposable
{
    private const UnixFileMode OWNER_ONLY = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const string WARNING = "credfeto-orchestrator: state: ";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("state-directories-");

    public void Dispose()
    {
        StateWritesTree.Remove(this._root);
    }

    [Fact]
    public async Task TheDirectoryAndItsParentAreMadeTheOwnersOnlyAsync()
    {
        string transcripts = this.InRoot("transcripts");
        Directory.CreateDirectory(transcripts);
        File.SetUnixFileMode(path: transcripts, mode: OWNER_ONLY | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        (int status, string printed, string error) = await this.RunAsync(
            "state",
            "ensure-item-dir",
            "--dir",
            transcripts + "/Issue_5"
        );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed + error);
        Assert.Equal(expected: OWNER_ONLY, actual: File.GetUnixFileMode(transcripts));
        Assert.Equal(expected: OWNER_ONLY, actual: File.GetUnixFileMode(transcripts + "/Issue_5"));
    }

    // Both chmods are tried, and each that fails is a line: here both, as the parent and the directory are /usr's
    [Fact]
    public async Task AChmodThatFailsOnARootOwnedDirectoryFailsTheCommandAsync()
    {
        File.CreateSymbolicLink(path: this.InRoot("usr"), pathToTarget: "/usr");

        (int status, string printed, string error) = await this.RunAsync(
            "state",
            "ensure-item-dir",
            "--dir",
            this.InRoot("usr/share")
        );

        Assert.Equal(expected: StateCommandRunner.StepFailed, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.Equal(
            expected: [WARNING + "chmod: changing permissions of", WARNING + "chmod: changing permissions of"],
            actual: error.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line[..60]).ToArray()
        );
    }

    // The parent a root-owned directory anyone may make a directory in (/tmp, through a link): its chmod fails, and
    // the directory's own chmod is still made
    [Fact]
    public async Task AChmodOfTheParentThatFailsStillRestrictsTheDirectoryAsync()
    {
        File.CreateSymbolicLink(path: this.InRoot("tmp"), pathToTarget: "/tmp");
        string name = "state-directories-" + Guid.NewGuid().ToString("N");
        string made = "/tmp/" + name;

        try
        {
            (int status, string printed, string error) = await this.RunAsync(
                "state",
                "ensure-item-dir",
                "--dir",
                this.InRoot("tmp/" + name)
            );

            Assert.Equal(expected: StateCommandRunner.StepFailed, actual: status);
            Assert.Equal(expected: string.Empty, actual: printed);
            Assert.Single(error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal(expected: OWNER_ONLY, actual: File.GetUnixFileMode(made));
        }
        finally
        {
            Directory.Delete(made);
        }
    }

    // mkdir -p fails on a dangling link, so neither chmod runs: the parent keeps its mode
    [Fact]
    public async Task AFailedMkdirStopsBeforeEitherChmodAsync()
    {
        string transcripts = this.InRoot("transcripts");
        Directory.CreateDirectory(transcripts);
        File.SetUnixFileMode(path: transcripts, mode: OWNER_ONLY | UnixFileMode.GroupRead);
        File.CreateSymbolicLink(path: transcripts + "/Issue_5", pathToTarget: "nowhere");

        (int status, string printed, string error) = await this.RunAsync(
            "state",
            "ensure-item-dir",
            "--dir",
            transcripts + "/Issue_5"
        );

        Assert.Equal(expected: StateCommandRunner.StepFailed, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.StartsWith(expectedStartString: WARNING + "mkdir -p", actualString: error, StringComparison.Ordinal);
        Assert.Single(error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(expected: OWNER_ONLY | UnixFileMode.GroupRead, actual: File.GetUnixFileMode(transcripts));
    }

    // A dash-led path with a slash is an option mkdir rejects, as it does every such argument the lib could build
    [Fact]
    public async Task ADashLedDirectoryFailsAtMkdirAsync()
    {
        (int status, string printed, string error) = await this.RunAsync("state", "ensure-item-dir", "--dir", "-m/x");

        Assert.Equal(expected: StateCommandRunner.StepFailed, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.StartsWith(expectedStartString: WARNING + "mkdir -p", actualString: error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("--vers")]
    [InlineData("-p")]
    public async Task ADashLedDirectoryWithNoSlashIsRefusedAsync(string directory)
    {
        (int status, string printed, string error) = await this.RunAsync(
            "state",
            "ensure-item-dir",
            "--dir",
            directory
        );

        Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.StartsWith(expectedStartString: WARNING + "--dir", actualString: error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APullRequestDirectoryOfItsOwnIsKeptAsync()
    {
        string transcripts = this.InRoot("transcripts");
        Directory.CreateDirectory(transcripts + "/PullRequest_12");
        await File.WriteAllTextAsync(
            path: transcripts + "/PullRequest_12/s.jsonl",
            contents: "{}\n",
            cancellationToken: this.CancellationToken()
        );

        (int status, string printed, string error) = await this.RunAsync(Pivot(transcripts));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "kept\n", actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: ["Issue_5", "PullRequest_12"], actual: Names(transcripts));
        Assert.Equal(expected: [".orchestrator-last-pivot"], actual: Names(transcripts + "/Issue_5"));
    }

    // find fails on a directory it cannot read, which counts as not empty
    [Theory]
    [InlineData(UnixFileMode.None, true)]
    [InlineData(UnixFileMode.UserWrite | UnixFileMode.UserExecute, true)]
    [InlineData(UnixFileMode.UserWrite | UnixFileMode.UserExecute, false)]
    [InlineData(UnixFileMode.UserExecute, false)]
    public async Task APullRequestDirectoryFindCannotReadIsKeptAsync(UnixFileMode mode, bool full)
    {
        string transcripts = this.InRoot("transcripts");
        string pullRequest = transcripts + "/PullRequest_12";
        Directory.CreateDirectory(full ? pullRequest + "/sub" : pullRequest);
        File.SetUnixFileMode(path: pullRequest, mode: mode);

        (int status, string printed, string error) = await this.RunAsync(Pivot(transcripts));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "kept\n", actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: ["Issue_5", "PullRequest_12"], actual: Names(transcripts));
        Assert.Equal(expected: mode, actual: File.GetUnixFileMode(pullRequest));
    }

    // An empty directory find can read is removed whatever its own mode, and the link made in its place
    [Theory]
    [InlineData(UnixFileMode.UserRead)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserExecute)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite)]
    public async Task AnEmptyPullRequestDirectoryFindCanReadIsReplacedAsync(UnixFileMode mode)
    {
        string transcripts = this.InRoot("transcripts");
        string pullRequest = transcripts + "/PullRequest_12";
        Directory.CreateDirectory(pullRequest);
        File.SetUnixFileMode(path: pullRequest, mode: mode);

        (int status, string printed, string error) = await this.RunAsync(Pivot(transcripts));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed + error);
        Assert.Equal(expected: "Issue_5", actual: new FileInfo(pullRequest).LinkTarget);
    }

    // The PR's path in a directory of its own that the user cannot write: rmdir, or ln -s, fails
    [Theory]
    [InlineData(true, "remove-failed\n")]
    [InlineData(false, "link-failed\n")]
    public async Task ARemoveOrLinkThatFailsIsSaidAsync(bool emptyDirectory, string expected)
    {
        string transcripts = this.InRoot("transcripts");
        string other = this.InRoot("other");
        Directory.CreateDirectory(transcripts);
        Directory.CreateDirectory(other);

        if (emptyDirectory)
        {
            Directory.CreateDirectory(other + "/PullRequest_12");
        }

        File.SetUnixFileMode(path: other, mode: UnixFileMode.UserRead | UnixFileMode.UserExecute);

        (int status, string printed, string error) = await this.RunAsync(
            "state",
            "link-pivot-dir",
            "--issue-dir",
            transcripts + "/Issue_5",
            "--pr-dir",
            other + "/PullRequest_12",
            "--activity",
            transcripts + "/Issue_5"
        );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: expected, actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: emptyDirectory ? ["PullRequest_12"] : [], actual: Names(other));
    }

    // The Issue's directory cannot be made (a file in the way): nothing after it is tried
    [Fact]
    public async Task AnIssueDirectoryThatCannotBeMadeStopsTheRestAsync()
    {
        string transcripts = this.InRoot("transcripts");
        Directory.CreateDirectory(transcripts);
        await File.WriteAllTextAsync(
            path: transcripts + "/Issue_5",
            contents: "x",
            cancellationToken: this.CancellationToken()
        );

        (int status, string printed, string error) = await this.RunAsync(Pivot(transcripts));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "issue-dir-failed\n", actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: ["Issue_5"], actual: Names(transcripts));
    }

    // touch of an activity path in a directory that is not there fails, and the link is made all the same
    [Fact]
    public async Task AnActivityThatCannotBeTouchedIsSaidAndTheRestGoesOnAsync()
    {
        string transcripts = this.InRoot("transcripts");
        Directory.CreateDirectory(transcripts);

        (int status, string printed, string error) = await this.RunAsync(
            "state",
            "link-pivot-dir",
            "--issue-dir",
            transcripts + "/Issue_5",
            "--pr-dir",
            transcripts + "/PullRequest_12",
            "--activity",
            transcripts + "/Issue_5/missing/x"
        );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "activity-failed\n", actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: "Issue_5", actual: new FileInfo(transcripts + "/PullRequest_12").LinkTarget);
    }

    [Fact]
    public async Task AFifoAtThePullRequestPathIsLeftAsItIsAsync()
    {
        string transcripts = this.InRoot("transcripts");
        Directory.CreateDirectory(transcripts);
        NativeMethods.Fifo(transcripts + "/PullRequest_12");

        (int status, string printed, string error) = await this.RunAsync(Pivot(transcripts));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed + error);
        Assert.Equal(expected: ["Issue_5", "PullRequest_12"], actual: Names(transcripts));
        Assert.True(
            condition: UnixFiles.StatusAt(
                directory: UnixFiles.WorkingDirectory,
                path: Encoding.UTF8.GetBytes(transcripts + "/PullRequest_12"),
                follow: false,
                error: out _
            )
                is { IsFifo: true },
            userMessage: "the FIFO was replaced"
        );
    }

    // touch opens a FIFO with no reader without blocking, fails, and sets its times by name instead
    [Fact]
    public async Task AFifoAsTheActivityFileHasItsTimesSetAsync()
    {
        string transcripts = this.InRoot("transcripts");
        string activity = transcripts + "/Issue_5/.orchestrator-last-pivot";
        Directory.CreateDirectory(transcripts + "/Issue_5");
        NativeMethods.Fifo(activity);
        File.SetLastWriteTimeUtc(path: activity, lastWriteTimeUtc: DateTime.UnixEpoch);

        (int status, string printed, string error) = await this.RunAsync(Pivot(transcripts));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed + error);
        Assert.NotEqual(expected: DateTime.UnixEpoch, actual: File.GetLastWriteTimeUtc(activity));
        Assert.Equal(expected: ["Issue_5", "PullRequest_12"], actual: Names(transcripts));
    }

    [Theory]
    [InlineData("--issue-dir", "--help")]
    [InlineData("--pr-dir", "-x/PullRequest_12")]
    [InlineData("--pr-dir", "(")]
    [InlineData("--pr-dir", "!")]
    [InlineData("--activity", "-")]
    [InlineData("--activity", "--help/x")]
    [InlineData("--issue-dir", "@ROOT@/transcripts/-s")]
    public async Task AnArgumentTheLibNeverPassesIsRefusedWithNothingChangedAsync(string option, string value)
    {
        string transcripts = this.InRoot("transcripts");
        Directory.CreateDirectory(transcripts);
        File.SetUnixFileMode(path: transcripts, mode: OWNER_ONLY | UnixFileMode.GroupRead);
        string[] args = Pivot(transcripts);
        args[Array.IndexOf(array: args, value: option) + 1] = value.Replace(
            oldValue: "@ROOT@",
            newValue: this._root.FullName,
            comparisonType: StringComparison.Ordinal
        );

        (int status, string printed, string error) = await this.RunAsync(args);

        Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.StartsWith(expectedStartString: WARNING, actualString: error, StringComparison.Ordinal);
        Assert.Equal(expected: [], actual: Names(transcripts));
        Assert.Equal(expected: OWNER_ONLY | UnixFileMode.GroupRead, actual: File.GetUnixFileMode(transcripts));
    }

    // An Issue directory with a leading dash fails at mkdir -p, so the other paths are never used
    [Fact]
    public async Task ADashLedIssueDirectoryFailsBeforeAnythingElseAsync()
    {
        (int status, string printed, string error) = await this.RunAsync(
            "state",
            "link-pivot-dir",
            "--issue-dir",
            "-x/Issue_5",
            "--pr-dir",
            "-x/PullRequest_12",
            "--activity",
            "-"
        );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "issue-dir-failed\n", actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
    }

    private static string[] Pivot(string transcripts)
    {
        return
        [
            "state",
            "link-pivot-dir",
            "--issue-dir",
            transcripts + "/Issue_5",
            "--pr-dir",
            transcripts + "/PullRequest_12",
            "--activity",
            transcripts + "/Issue_5/.orchestrator-last-pivot",
        ];
    }

    private string InRoot(string name)
    {
        return this._root.FullName + "/" + name;
    }

    private static string[] Names(string directory)
    {
        return
        [
            .. new DirectoryInfo(directory)
                .EnumerateFileSystemInfos()
                .Select(entry => entry.Name)
                .Order(StringComparer.Ordinal),
        ];
    }

    private async Task<(int Status, string Printed, string Error)> RunAsync(params string[] args)
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();
        StateCommandRunner runner = new(
            queries: new StateQueries(TimeProvider.System),
            input: () => Stream.Null,
            environment: _ => null
        );

        int status = await runner.RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (status, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }
}
