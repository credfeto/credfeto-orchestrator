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

namespace Credfeto.Orchestrator.State.Tests;

// The writes the parity fixture cannot hold: a FIFO in the file's place (touch sets its times, >> would open it), the
// time a touch leaves, and what the commands print
[SupportedOSPlatform("linux")]
[Collection(UmaskSerial.Name)]
public sealed class StateFileEditsTests : TestBase, IDisposable
{
    private static readonly DateTime OldTime = DateTime.UnixEpoch.AddSeconds(978307200);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("state-file-edits-");

    public void Dispose()
    {
        StateWritesTree.Remove(this._root);
    }

    [Fact]
    public async Task AFifoInAMarkersPlaceHasItsTimesSetAsTouchSetsThemAsync()
    {
        // touch opens it without blocking, which fails with no reader, then sets its times by name
        string marker = this.Session("Issue_9.plan-block");
        NativeMethods.Fifo(marker);
        File.SetLastWriteTimeUtc(path: marker, lastWriteTimeUtc: OldTime);

        (int status, string printed, string error) = await this.RunAsync(
            this.Item(command: "mark", kind: "plan-block")
        );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: ["Issue_9.plan-block"], actual: this.Names());
        Assert.NotEqual(expected: OldTime, actual: File.GetLastWriteTimeUtc(marker));
        Assert.True(
            condition: UnixFiles.StatusAt(
                directory: UnixFiles.WorkingDirectory,
                path: Encoding.UTF8.GetBytes(marker),
                follow: false,
                error: out _
            )
                is { IsFifo: true },
            userMessage: "the FIFO was replaced"
        );
    }

    [Fact]
    public async Task AFifoInTheSessionDenialsFilesPlaceIsRefusedAsync()
    {
        NativeMethods.Fifo(this.Session("session-denials.2026-11-28"));

        (int status, _, string error) = await this.RunAsync([
            "state",
            "append-session-denials",
            "--state-dir",
            this._root.Parent!.FullName,
            "--owner",
            this._root.Name,
            "--day",
            "2026-11-28",
            "--time",
            "t",
            "--repo",
            "o/r",
            "--type",
            "Issue",
            "--id",
            "9",
            "--denials",
            "0",
            "--stalled",
            "0",
            "--quit",
            "0",
            "--commands",
            "-",
        ]);

        Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
        Assert.Contains(expectedSubstring: "a FIFO with no reader", actualString: error, StringComparison.Ordinal);
        Assert.Equal(expected: ["session-denials.2026-11-28"], actual: this.Names());
    }

    [Fact]
    public async Task AFifoIsRemovedAsRmRemovesItAsync()
    {
        NativeMethods.Fifo(this.Session("Issue_9.blocked"));

        (int status, string printed, string error) = await this.RunAsync(this.Item(command: "clear", kind: "blocked"));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Empty(this.Names());
    }

    [Fact]
    public async Task AMarkSetsAnExistingMarkersTimesToNowAsync()
    {
        string marker = this.Session("Issue_9.plan-block");
        await File.WriteAllTextAsync(path: marker, contents: "kept", cancellationToken: this.CancellationToken());
        File.SetLastAccessTimeUtc(path: marker, lastAccessTimeUtc: OldTime);
        File.SetLastWriteTimeUtc(path: marker, lastWriteTimeUtc: OldTime);
        DateTime before = TimeProvider.System.GetUtcNow().UtcDateTime.AddSeconds(-5);

        (int status, _, _) = await this.RunAsync(this.Item(command: "mark", kind: "plan-block"));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.True(condition: File.GetLastWriteTimeUtc(marker) > before, userMessage: "modification time not now");
        Assert.True(condition: File.GetLastAccessTimeUtc(marker) > before, userMessage: "access time not now");
        Assert.Equal(
            expected: "kept",
            actual: await File.ReadAllTextAsync(path: marker, cancellationToken: this.CancellationToken())
        );
    }

    [Fact]
    public async Task ThePreflightRecordPrintsTheImageAndCountAsync()
    {
        string record = this.Session("Issue_9.preflight-failure");
        await File.WriteAllTextAsync(
            path: record,
            contents: "img head 4\n",
            cancellationToken: this.CancellationToken()
        );

        (int status, string printed, string error) = await this.RunAsync([
            "state",
            "record-preflight-failure",
            "--session-dir",
            this._root.FullName,
            "--type",
            "Issue",
            "--id",
            "9",
            "--image",
            "img",
            "--head",
            "head",
        ]);

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "img 5", actual: printed);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(
            expected: "img head 5\n",
            actual: await File.ReadAllTextAsync(path: record, cancellationToken: this.CancellationToken())
        );
    }

    [Fact]
    public async Task NoRateLimitFileIsNothingToRemoveAsync()
    {
        (int status, string printed, string error) = await this.RunAsync([
            "state",
            "clear-rate-limit",
            "--state-dir",
            this._root.FullName,
            "--owner",
            "nobody",
        ]);

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed + error);
    }

    private string Session(string name)
    {
        return this._root.FullName + "/" + name;
    }

    private string[] Names()
    {
        return [.. this._root.EnumerateFileSystemInfos().Select(entry => entry.Name).Order(StringComparer.Ordinal)];
    }

    private string[] Item(string command, string kind)
    {
        return ["state", command, "--session-dir", this._root.FullName, "--type", "Issue", "--id", "9", "--kind", kind];
    }

    private async Task<(int Status, string Printed, string Error)> RunAsync(string[] args)
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();
        StateCommandRunner runner = new(queries: new StateQueries(TimeProvider.System));

        int status = await runner.RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (status, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }
}
