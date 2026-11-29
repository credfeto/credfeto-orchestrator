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

// The per-item state directories the parity fixture cannot hold: a PR directory the tool cannot read (which the
// fixture's listing could not read either), FIFOs, and paths with no parent part, which bash would make in its own
// working directory
[SupportedOSPlatform("linux")]
[Collection(UmaskSerial.Name)]
public sealed class StateDirectoriesTests : TestBase, IDisposable
{
    private const UnixFileMode OWNER_ONLY = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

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

    [Theory]
    [InlineData("Issue_5")]
    [InlineData("/Issue_5")]
    public async Task APathWithNoParentPartIsLeftToBashAsync(string directory)
    {
        (int status, string printed, string error) = await this.RunAsync(
            "state",
            "ensure-item-dir",
            "--dir",
            directory
        );

        Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.StartsWith(
            expectedStartString: "credfeto-orchestrator: state: --dir",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.False(condition: Directory.Exists(directory), userMessage: directory + " was made");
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

    [Fact]
    public async Task APullRequestDirectoryTheToolCannotReadIsLeftToBashBeforeAnythingChangesAsync()
    {
        string transcripts = this.InRoot("transcripts");
        string pullRequest = transcripts + "/PullRequest_12";
        Directory.CreateDirectory(pullRequest + "/sub");
        File.SetUnixFileMode(path: transcripts, mode: OWNER_ONLY | UnixFileMode.GroupRead);
        File.SetUnixFileMode(path: pullRequest, mode: UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        try
        {
            (int status, string printed, string error) = await this.RunAsync(Pivot(transcripts));

            Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
            Assert.Equal(expected: string.Empty, actual: printed);
            Assert.Contains(
                expectedSubstring: "which find takes as not empty",
                actualString: error,
                comparisonType: StringComparison.Ordinal
            );
            Assert.Equal(expected: ["PullRequest_12"], actual: Names(transcripts));
            Assert.Equal(expected: OWNER_ONLY | UnixFileMode.GroupRead, actual: File.GetUnixFileMode(transcripts));
        }
        finally
        {
            File.SetUnixFileMode(path: pullRequest, mode: OWNER_ONLY);
        }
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
        Assert.False(
            condition: UnixFiles.Status(transcripts + "/PullRequest_12") is { IsSymbolicLink: true },
            userMessage: "the FIFO was replaced"
        );
    }

    [Fact]
    public async Task AFifoAsTheActivityFileIsLeftToBashAsync()
    {
        string transcripts = this.InRoot("transcripts");
        Directory.CreateDirectory(transcripts + "/Issue_5");
        NativeMethods.Fifo(transcripts + "/Issue_5/.orchestrator-last-pivot");

        (int status, string printed, _) = await this.RunAsync(Pivot(transcripts));

        Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.Equal(expected: ["Issue_5"], actual: Names(transcripts));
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
