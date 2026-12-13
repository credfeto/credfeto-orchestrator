using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// The record writes (save-precheck-result, save-last-diagnostic, record-pull-duration, record-preflight-failure,
// append-session-denials) and the ports they read their files with, against what bash 5.3.20, GNU grep 3.12 and
// coreutils 9.12 were seen to do on the same input
[SupportedOSPlatform("linux")]
[Collection(UmaskSerial.Name)]
public sealed class StateShellRecordsTests : TestBase, IDisposable
{
    private const int BUILD_UMASK = 0x12;

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("state-records-");
    private readonly int _umask = NativeMethods.SetUmask(BUILD_UMASK);

    public void Dispose()
    {
        NativeMethods.SetUmask(this._umask);
        StateWritesTree.Remove(this._root);
    }

    [Theory]
    [InlineData("0", 1L)]
    [InlineData("00", 1L)]
    [InlineData("07", 8L)]
    [InlineData("010", 9L)]
    [InlineData("1", 2L)]
    [InlineData("9223372036854775807", long.MinValue)]
    [InlineData("9223372036854775808", -9223372036854775807L)]
    [InlineData("18446744073709551615", 0L)]
    [InlineData("18446744073709551617", 2L)]
    [InlineData("99999999999999999999", 7766279631452241920L)]
    [InlineData("0777777777777777777777", long.MinValue)]
    [InlineData("07777777777777777777777", 0L)]
    public static void TheCountGoesUpAsBashArithmeticAddsOne(string value, long expected)
    {
        Assert.True(
            BashArithmetic.TryIncrement(value: Bytes(value), result: out long result, error: out _),
            userMessage: "bash's arithmetic failed"
        );
        Assert.Equal(expected: expected, actual: result);
    }

    [Theory]
    [InlineData("08", "08: value too great for base (error token is \"08\")")]
    [InlineData("0008", "0008: value too great for base (error token is \"0008\")")]
    [InlineData("²", "²: arithmetic syntax error: operand expected (error token is \"²\")")]
    [InlineData("٣1", "٣1: arithmetic syntax error: operand expected (error token is \"٣1\")")]
    [InlineData("1²", "1²: arithmetic syntax error: invalid arithmetic operator (error token is \"²\")")]
    [InlineData("1٣2", "1٣2: arithmetic syntax error: invalid arithmetic operator (error token is \"٣2\")")]
    [InlineData("08٣", "08: value too great for base (error token is \"08\")")]
    [InlineData("0٣", "0٣: arithmetic syntax error: invalid arithmetic operator (error token is \"٣\")")]
    public static void ACountBashCannotAddToFailsWithItsMessage(string value, string expected)
    {
        Assert.False(
            BashArithmetic.TryIncrement(value: Bytes(value), result: out _, error: out string error),
            userMessage: "bash's arithmetic worked"
        );
        Assert.Equal(expected: expected, actual: error);
    }

    [Theory]
    [InlineData("img head 3\\n", false, "img", "head", "3")]
    [InlineData("  img\\thead  3  \\n", false, "img", "head", "3")]
    [InlineData("img head 3 4  \\n", false, "img", "head", "3 4")]
    [InlineData("img\\n", false, "img", "", "")]
    [InlineData("img head", false, "img", "head", "")]
    [InlineData("\\x00img h\\x00ead 3", false, "img", "head", "3")]
    [InlineData("img head 3\\r\\n", false, "img", "head", "3\\r")]
    [InlineData("img head \\x01 \\n", false, "img", "head", "\\x01")]
    [InlineData("img head 3 \\x01 \\n", false, "img", "head", "3 \\x01")]
    [InlineData("img \\x7f head 3\\n", false, "img", "\\x7f", "head 3")]
    [InlineData("i \\xc3\\x01 h 3\\n", false, "i", "\\xc3\\x01", "h 3")]
    [InlineData("i \\xc3\\x01 h 3\\n", true, "i", "\\xc3\\x01 h", "3")]
    [InlineData("i h \\xc3\\x003\\n", false, "i", "h", "\\xc33")]
    [InlineData("i h \\xc3\\x003\\n", true, "i", "h", "\\xc3")]
    [InlineData("\\t\\t\\n", true, "", "", "")]
    [InlineData("a b c d\\te \\n", true, "a", "b", "c d\\te")]
    public static void TheRecordIsReadAsReadRSplitsItIntoThree(
        string content,
        bool utf8,
        string image,
        string head,
        string failures
    )
    {
        IReadOnlyList<byte[]> fields = StateRead.ReadFirstLineFields(
            content: PrintfEscapes.Decode(content),
            utf8: utf8,
            count: 3
        );

        Assert.Equal(
            expected: [image, head, failures],
            actual: fields.Select(PrintfEscapes.Encode),
            comparer: StringComparer.Ordinal
        );
    }

    [Theory]
    [InlineData("1\\n2\\x00\\n3\\n", true)]
    [InlineData("1\\n\\x00x\\n", true)]
    [InlineData("1\\n2\\x00", true)]
    [InlineData("x\\x00", false)]
    [InlineData("\\x00", false)]
    [InlineData("a\\x00b\\x007\\n", true)]
    [InlineData("1\\n2\\n", false)]
    public static void GrepSaysABinaryFileMatchesWhenALineAfterTheNulMatches(string content, bool matches)
    {
        Assert.Equal(
            expected: matches,
            actual: StateGrep.BinaryMatches(content: PrintfEscapes.Decode(content), failed: false, hole: false)
        );
    }

    [Fact]
    public async Task ThePrecheckResultIsWrittenThroughItsTemporaryFileAsync()
    {
        (int status, string printed, string error) = await this.RunAsync(this.Precheck());

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: printed + error);
        Assert.Equal(expected: "abc\npass\n", actual: await this.ReadAsync("s/k.precheck"));
        Assert.Equal(expected: ["s", "s/k.precheck"], actual: this.Names());
    }

    [Fact]
    public async Task APrecheckTemporaryDirectoryFailsTheWriteAndStaysAsync()
    {
        Directory.CreateDirectory(this.Path("s/k.precheck.tmp"));

        (int status, _, string error) = await this.RunAsync(this.Precheck());

        Assert.Equal(expected: StateCommandRunner.StepFailed, actual: status);
        Assert.StartsWith(
            expectedStartString: "credfeto-orchestrator: state: > ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: ["s", "s/k.precheck.tmp"], actual: this.Names());
    }

    [Fact]
    public async Task APrecheckFileThatIsADirectoryTakesTheTemporaryFileInAsync()
    {
        Directory.CreateDirectory(this.Path("s/k.precheck"));

        (int status, _, _) = await this.RunAsync(this.Precheck());

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "abc\npass\n", actual: await this.ReadAsync("s/k.precheck/k.precheck.tmp"));
    }

    [Fact]
    public async Task APrecheckTemporaryFileLinkedToTheFileIsRemovedWhenMvFailsAsync()
    {
        Directory.CreateDirectory(this.Path("s"));
        await this.WriteAsync(name: "s/k.precheck", contents: "old\n");
        NativeMethods.HardLink(existing: this.Path("s/k.precheck"), path: this.Path("s/k.precheck.tmp"));

        (int status, _, _) = await this.RunAsync(this.Precheck());

        // mv refuses to move a file onto another name of itself; rm -f then removes the temporary name
        Assert.Equal(expected: StateCommandRunner.StepFailed, actual: status);
        Assert.Equal(expected: ["s", "s/k.precheck"], actual: this.Names());
        Assert.Equal(expected: "abc\npass\n", actual: await this.ReadAsync("s/k.precheck"));
    }

    [Fact]
    public async Task TheLastDiagnosticIsTheTextWithoutTheHereStringsNewlineAsync()
    {
        (int status, _, _) = await this.RunAsync(
            args: ["state", "save-last-diagnostic", "--session-dir", this.Path("s"), "--type", "Issue", "--id", "9"],
            input: "line one\nline two\n\n"u8.ToArray()
        );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "line one\nline two\n", actual: await this.ReadAsync("s/Issue_9.last-diagnostic"));
    }

    [Fact]
    public async Task ThePullDurationHistoryKeepsTheLastDigitLinesAsync()
    {
        Directory.CreateDirectory(this.Path("o"));
        await this.WriteAsync(
            name: "o/pull-durations",
            contents: string.Join(separator: '\n', values: Enumerable.Range(start: 1, count: 12)) + "\nx\n-3\n 4\n0013"
        );

        (int status, _, string error) = await this.RunAsync(this.PullDuration(duration: "7\n8", size: "10"));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(
            expected: "6\n7\n8\n9\n10\n11\n12\n0013\n7\n8\n",
            actual: await this.ReadAsync("o/pull-durations")
        );
        Assert.Equal(expected: ["o", "o/pull-durations"], actual: this.Names());
    }

    [Fact]
    public async Task ABinaryPullDurationHistoryIsSaidOnStderrAndDroppedAsync()
    {
        Directory.CreateDirectory(this.Path("o"));
        await this.WriteAsync(name: "o/pull-durations", contents: "1\n2\0\n3\n");

        (int status, _, string error) = await this.RunAsync(this.PullDuration(duration: "5", size: "10"));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(
            expected: $"credfeto-orchestrator: state: grep: {this.Path("o/pull-durations")}: binary file matches\n",
            actual: error.ReplaceLineEndings("\n")
        );
        Assert.Equal(expected: "5\n", actual: await this.ReadAsync("o/pull-durations"));
    }

    [Fact]
    public async Task AFailedPullDurationMoveLeavesTheTemporaryFileAsync()
    {
        Directory.CreateDirectory(this.Path("o"));
        await this.WriteAsync(name: "o/pull-durations", contents: "4\n");
        NativeMethods.HardLink(existing: this.Path("o/pull-durations"), path: this.Path("o/pull-durations.tmp"));

        (int status, _, _) = await this.RunAsync(this.PullDuration(duration: "5", size: "10"));

        Assert.Equal(expected: StateCommandRunner.StepFailed, actual: status);
        Assert.Equal(expected: ["o", "o/pull-durations", "o/pull-durations.tmp"], actual: this.Names());
        Assert.Equal(expected: "4\n5\n", actual: await this.ReadAsync("o/pull-durations"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("002")]
    [InlineData("1234567890123456789")]
    [InlineData("+1")]
    [InlineData("-5")]
    [InlineData("1k")]
    public async Task AHistorySizeTheLibNeverPassesIsRefusedAsync(string size)
    {
        (int status, _, _) = await this.RunAsync(this.PullDuration(duration: "5", size: size));

        Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
        Assert.Empty(this.Names());
    }

    [Theory]
    [InlineData("img head 07\n", "C.UTF-8", "img head 8\n", "img 8")]
    [InlineData("img head 3 \n", "C.UTF-8", "img head 4\n", "img 4")]
    [InlineData("img other 3\n", "C.UTF-8", "img head 1\n", "img 1")]
    [InlineData("img head 18446744073709551615\n", "C", "img head 0\n", "img 0")]
    [InlineData("img head ²\n", "C.UTF-8", "img head 1\n", "img 1")]
    public async Task ThePreflightRecordCountsAsBashCountsAsync(
        string record,
        string locale,
        string written,
        string printed
    )
    {
        Directory.CreateDirectory(this.Path("s"));
        await this.WriteAsync(name: "s/Issue_9.preflight-failure", contents: record);

        (int status, string output, string error) = await this.RunAsync(args: this.Preflight(), locale: locale);

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: printed, actual: output);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: written, actual: await this.ReadAsync("s/Issue_9.preflight-failure"));
    }

    [Theory]
    [InlineData("img head 09\n", "C.UTF-8", "09: value too great for base (error token is \"09\")")]
    [InlineData("img head ²\n", "en_US.UTF-8", "²: arithmetic syntax error: operand expected (error token is \"²\")")]
    public async Task APreflightCountBashCannotAddToFailsWithNothingWrittenAsync(
        string record,
        string locale,
        string message
    )
    {
        Directory.CreateDirectory(this.Path("s"));
        await this.WriteAsync(name: "s/Issue_9.preflight-failure", contents: record);

        (int status, string output, string error) = await this.RunAsync(args: this.Preflight(), locale: locale);

        Assert.Equal(expected: StateCommandRunner.StepFailed, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(
            expected: "credfeto-orchestrator: state: " + message + "\n",
            actual: error.ReplaceLineEndings("\n")
        );
        Assert.Equal(expected: record, actual: await this.ReadAsync("s/Issue_9.preflight-failure"));
    }

    [Fact]
    public async Task ASessionDenialsLineIsAppendedAsync()
    {
        Directory.CreateDirectory(this.Path("o"));
        await this.WriteAsync(name: "o/day", contents: "first\n");
        File.CreateSymbolicLink(path: this.Path("o/session-denials.2026-11-28"), pathToTarget: "day");

        (int status, _, _) = await this.RunAsync(this.SessionDenials("2026-11-28"));
        (int created, _, _) = await this.RunAsync(this.SessionDenials("2026-11-29\n"));

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: StateQueries.Answered, actual: created);
        Assert.Equal(expected: "first\nt\to/r\tIssue\t9\t2\t0\t1\t-\n", actual: await this.ReadAsync("o/day"));
        Assert.Equal(
            expected: "t\to/r\tIssue\t9\t2\t0\t1\t-\n",
            actual: await this.ReadAsync("o/session-denials.2026-11-29")
        );
    }

    private string[] Precheck()
    {
        return
        [
            "state",
            "save-precheck-result",
            "--session-dir",
            this.Path("s"),
            "--key",
            "k",
            "--sha",
            "abc",
            "--status",
            "pass",
        ];
    }

    private string[] PullDuration(string duration, string size)
    {
        return
        [
            "state",
            "record-pull-duration",
            "--state-dir",
            this._root.FullName,
            "--owner",
            "o",
            "--duration",
            duration,
            "--history-size",
            size,
        ];
    }

    private string[] Preflight()
    {
        return
        [
            "state",
            "record-preflight-failure",
            "--session-dir",
            this.Path("s"),
            "--type",
            "Issue",
            "--id",
            "9",
            "--image",
            "img",
            "--head",
            "head",
        ];
    }

    private string[] SessionDenials(string day)
    {
        return
        [
            "state",
            "append-session-denials",
            "--state-dir",
            this._root.FullName,
            "--owner",
            "o",
            "--day",
            day,
            "--time",
            "t",
            "--repo",
            "o/r",
            "--type",
            "Issue",
            "--id",
            "9",
            "--denials",
            "2",
            "--stalled",
            "0",
            "--quit",
            "1",
            "--commands",
            "-",
        ];
    }

    private string Path(string name)
    {
        return this._root.FullName + "/" + name;
    }

    private Task WriteAsync(string name, string contents)
    {
        return File.WriteAllTextAsync(
            path: this.Path(name),
            contents: contents,
            cancellationToken: this.CancellationToken()
        );
    }

    private Task<string> ReadAsync(string name)
    {
        return File.ReadAllTextAsync(path: this.Path(name), cancellationToken: this.CancellationToken());
    }

    private string[] Names()
    {
        return
        [
            .. this
                ._root.EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
                .Select(entry => entry.FullName[(this._root.FullName.Length + 1)..])
                .Order(StringComparer.Ordinal),
        ];
    }

    private Task<(int Status, string Printed, string Error)> RunAsync(string[] args)
    {
        return this.RunAsync(args: args, input: [], locale: "C.UTF-8");
    }

    private Task<(int Status, string Printed, string Error)> RunAsync(string[] args, string locale)
    {
        return this.RunAsync(args: args, input: [], locale: locale);
    }

    private Task<(int Status, string Printed, string Error)> RunAsync(string[] args, byte[] input)
    {
        return this.RunAsync(args: args, input: input, locale: "C.UTF-8");
    }

    // The command with LC_ALL the locale (and no other locale variable) in its environment
    private async Task<(int Status, string Printed, string Error)> RunAsync(string[] args, byte[] input, string locale)
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();
        StateCommandRunner runner = new(
            queries: new StateQueries(TimeProvider.System),
            input: () => new MemoryStream(input),
            environment: name => StringComparer.Ordinal.Equals(x: name, y: "LC_ALL") ? locale : null
        );

        int status = await runner.RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (status, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }
}
