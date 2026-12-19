using System.IO;
using System.Runtime.Versioning;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// The runaway backstop main asks before it works an item: runaway once its total has reached the cap, as bash's
// [ total -ge max ] decides it, else first-touch for a pull request with neither an invocations nor an infra-failures
// file, else worked
[SupportedOSPlatform("linux")]
public sealed class RunawayBackstopTests : TestBase, System.IDisposable
{
    private readonly DirectoryInfo _root;

    public RunawayBackstopTests()
    {
        this._root = Directory.CreateTempSubdirectory("state-backstop-");
    }

    private string Session => this._root.FullName;

    public void Dispose()
    {
        this._root.Delete(recursive: true);
    }

    [Theory]
    [InlineData("20", "20", true)]
    [InlineData("21", "20", true)]
    [InlineData("19", "20", false)]
    [InlineData(" 20", "20 ", true)]
    [InlineData("\t20\n", "+20", true)]
    [InlineData("020", "20", true)]
    [InlineData("08", "8", true)]
    [InlineData("-0", "0", true)]
    [InlineData("-1", "0", false)]
    [InlineData("9223372036854775807", "9223372036854775807", true)]
    [InlineData("9223372036854775808", "1", false)]
    [InlineData("-9223372036854775808", "-9223372036854775808", true)]
    [InlineData("", "0", false)]
    [InlineData("0", "", false)]
    [InlineData("1 5", "1", false)]
    [InlineData("0x10", "1", false)]
    [InlineData("1e3", "1", false)]
    [InlineData("++1", "0", false)]
    [InlineData("-", "-", false)]
    [InlineData("١٥", "1", false)]
    [InlineData("１５", "1", false)]
    public static void GreaterOrEqualIsBashsIntegerTest(string left, string right, bool expected)
    {
        Assert.Equal(expected: expected, actual: BashTest.IsGreaterOrEqual(left: left, right: right));
    }

    [Theory]
    [InlineData("PullRequest", "20", "20", "runaway")]
    [InlineData("PullRequest", "19", "20", "first-touch")]
    [InlineData("PullRequest", "x", "20", "first-touch")]
    [InlineData("Issue", "20", "20", "runaway")]
    [InlineData("Issue", "19", "20", "worked")]
    [InlineData("Issue", "", "", "worked")]
    public void AnItemWithNoFilesIsAnsweredByItsTotalAndType(string itemType, string total, string max, string expected)
    {
        Assert.Equal(expected: expected + "\n", actual: this.Answer(itemType: itemType, total: total, max: max));
    }

    [Theory]
    [InlineData("invocations")]
    [InlineData("infra-failures")]
    public void APullRequestWithEitherFileHasBeenWorked(string suffix)
    {
        File.WriteAllText(path: this.Session + "/PullRequest_7." + suffix, contents: "");

        Assert.Equal(expected: "worked\n", actual: this.Answer(itemType: "PullRequest", total: "0", max: "20"));
        Assert.Equal(expected: "runaway\n", actual: this.Answer(itemType: "PullRequest", total: "20", max: "20"));
    }

    [Fact]
    public void OnlyARegularFileOrALinkToOneCountsAsWorked()
    {
        Directory.CreateDirectory(this.Session + "/PullRequest_7.invocations");
        File.CreateSymbolicLink(path: this.Session + "/PullRequest_7.infra-failures", pathToTarget: "missing");
        Assert.Equal(expected: "first-touch\n", actual: this.Answer(itemType: "PullRequest", total: "0", max: "20"));

        File.WriteAllText(path: this.Session + "/missing", contents: "2\n");
        Assert.Equal(expected: "worked\n", actual: this.Answer(itemType: "PullRequest", total: "0", max: "20"));
    }

    [Fact]
    public void AnIssuesFilesDoNotMakeItAFirstTouch()
    {
        Assert.Equal(expected: "worked\n", actual: this.Answer(itemType: "Issue", total: "0", max: "20"));
    }

    [Fact]
    public void TheBackstopLeavesTheStateAsItFoundIt()
    {
        this.Answer(itemType: "PullRequest", total: "20", max: "20");
        this.Answer(itemType: "Issue", total: "0", max: "20");

        Assert.Empty(Directory.GetFileSystemEntries(this.Session));
    }

    private string Answer(string itemType, string total, string max)
    {
        StateResult result = StateQueries.RunawayBackstop(
            sessionDirectory: this.Session,
            itemType: itemType,
            itemId: "7",
            total: total,
            max: max
        );

        Assert.Equal(expected: StateQueries.Answered, actual: result.ExitCode);

        return Encoding.ASCII.GetString(result.Output.Span);
    }
}
