using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The pull request read of main's direct pull-request path (slice 119 of ~126): fetch_pr_json's gh calls, retries and
// sleeps, read_pr_fields' mktemp, tool call, records, rm and checks, then main's open test, answered with the verdict,
// the reason and the hand-back
public sealed class PullRequestReadTests : TestBase
{
    private const string GH_ARGUMENTS =
        "gh pr view 5 --repo acme/r1 --json state,title,body,isDraft,labels,headRefOid,headRefName,baseRefName,comments,"
        + "reviews,reviewDecision,reviewRequests,assignees,milestone,statusCheckRollup,mergeable,mergeStateStatus,"
        + "autoMergeRequest,author,commits,files,isCrossRepository,closingIssuesReferences";

    private const string JSON = "{\"state\":\"OPEN\"}";

    [Fact]
    public static void AnOpenPullRequestIsReadAsBashReadsIt()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON + "\n\n"));

        string answer = Read(tools: tools, request: Request(login: "bot"));

        Assert.Equal(expected: @"read\0open\0\042\0", actual: answer);
        Assert.Equal(
            expected:
            [
                "capture /bin/gh " + GH_ARGUMENTS,
                "as-is-capture /bin/mktemp mktemp",
                "piped /opt/tool /opt/tool discovery pr-fields-for --me bot > /tmp/tmp.fields",
                "run /bin/rm rm -f /tmp/tmp.fields",
            ],
            actual: tools.Calls
        );
        Assert.Equal(expected: JSON, actual: Encoding.UTF8.GetString(tools.Inputs.Single()));
        Assert.Equal(expected: JSON + "\0" + Fields(count: 21), actual: Encoding.UTF8.GetString(tools.Content!));
    }

    [Fact]
    public static void WithoutALoginTheFieldsArePrFields()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 20));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON));

        Assert.Equal(
            expected: @"read\0open\0\042\0",
            actual: Read(tools: tools, request: Request(login: string.Empty))
        );
        Assert.Equal(
            expected: "piped /opt/tool /opt/tool discovery pr-fields > /tmp/tmp.fields",
            actual: tools.Calls[2]
        );
    }

    // Each command gets the child's environment with "_" its path; the tool call the MCP URL assignment first, as bash
    // puts a temporary assignment
    [Fact]
    public static void EachCommandGetsTheChildsEnvironmentWithItsPath()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON));

        _ = Read(tools: tools, request: Request(login: "bot"));

        Assert.Equal(expected: ["A=1", "_=/bin/gh", "B=2"], actual: Texts(tools.Environments[0]));
        Assert.Equal(expected: ["A=1", "_=/bin/mktemp", "B=2"], actual: Texts(tools.Environments[1]));
        Assert.Equal(
            expected: ["ORCHESTRATOR_CFWF_MCP_URL=https://mcp.example/mcp", "A=1", "_=/opt/tool", "B=2"],
            actual: Texts(tools.Environments[2])
        );
        Assert.Equal(expected: ["A=1", "_=/bin/rm", "B=2"], actual: Texts(tools.Environments[3]));
    }

    [Theory]
    [InlineData("OPEN", "open")]
    [InlineData("OPEN\n\n", "open")]
    [InlineData("CLOSED", "closed")]
    [InlineData("MERGED", "closed")]
    [InlineData("OPEN ", "closed")]
    [InlineData("open", "closed")]
    [InlineData("", "closed")]
    public static void OnlyTheStateOpenIsOpenAsMainsTestHasIt(string state, string verdict)
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21, state: state));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON));

        Assert.Equal(expected: @"read\0" + verdict + @"\0\042\0", actual: Read(tools: tools, request: Request()));
    }

    [Fact]
    public static void AFailedFetchIsTriedAgainUpToTheAttemptsWithASleepBetween()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.Sleep = FakePullRequestReadTools.Output(status: 0, output: "z");
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 1, output: "partial"));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 4, output: string.Empty));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON + "\n"));

        string answer = Read(tools: tools, request: Request(attempts: "3", delay: "2"));

        Assert.Equal(expected: @"read\0open\0\042\0", actual: answer);
        Assert.Equal(
            expected:
            [
                "capture /bin/gh " + GH_ARGUMENTS,
                "as-is-capture /bin/sleep sleep 2",
                "capture /bin/gh " + GH_ARGUMENTS,
                "as-is-capture /bin/sleep sleep 2",
                "capture /bin/gh " + GH_ARGUMENTS,
            ],
            actual: tools.Calls.GetRange(index: 0, count: 5)
        );
        // what the sleeps printed comes before gh's answer, as the function printed it
        Assert.Equal(expected: "zz" + JSON, actual: Encoding.UTF8.GetString(tools.Inputs.Single()));
    }

    [Fact]
    public static void WithoutADelayNothingSleeps()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.Found.Remove("sleep");
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 1, output: string.Empty));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON));

        Assert.Equal(expected: @"read\0open\0\042\0", actual: Read(tools: tools, request: Request(attempts: "2")));
        Assert.Equal(
            expected: 2,
            actual: tools.Calls.Count(static c => c.StartsWith("capture", StringComparison.Ordinal))
        );
        Assert.DoesNotContain(collection: tools.Calls, filter: static c =>
            c.Contains("sleep", StringComparison.Ordinal)
        );
    }

    [Fact]
    public static void EveryAttemptFailingIsAFetchFailureWithWhatTheSleepsPrinted()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.Sleep = FakePullRequestReadTools.Output(status: 0, output: "s\n");

        string answer = Read(tools: tools, request: Request(attempts: "3", delay: "1"));

        Assert.Equal(expected: @"read\0fetch-failed\0\042\0", actual: answer);
        Assert.Equal(expected: 5, actual: tools.Calls.Count);
        Assert.Equal(expected: "s\ns\0", actual: Encoding.UTF8.GetString(tools.Content!));
    }

    [Fact]
    public static void NoAttemptsIsAFetchFailureWithNothingRun()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));

        Assert.Equal(
            expected: @"read\0fetch-failed\0\042\0",
            actual: Read(tools: tools, request: Request(attempts: "0"))
        );
        Assert.Empty(tools.Calls);
    }

    // bash's own "command not found" goes to the 2>/dev/null of the call: each attempt fails without a word
    [Fact]
    public static void AMissingGhFailsEachAttemptSilently()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.Found.Remove("gh");

        Assert.Equal(
            expected: @"read\0fetch-failed\0\042\0",
            actual: Read(tools: tools, request: Request(attempts: "2", delay: "1"))
        );
        Assert.Equal(expected: ["as-is-capture /bin/sleep sleep 1"], actual: tools.Calls);
    }

    [Fact]
    public static void AFailedMktempFailsTheFieldsWithNothingMoreRun()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON));
        tools.MakeTemporary = FakePullRequestReadTools.Output(status: 1, output: string.Empty);

        Assert.Equal(expected: @"read\0fields-failed\0mktemp\042\0", actual: Read(tools: tools, request: Request()));
        Assert.Equal(expected: 2, actual: tools.Calls.Count);
        Assert.Equal(expected: JSON + "\0", actual: Encoding.UTF8.GetString(tools.Content!));
    }

    [Theory]
    [InlineData(3, 21, "true", "exit:3")]
    [InlineData(1, 21, "true", "exit:1")]
    [InlineData(0, 20, "true", "count:20")]
    [InlineData(0, 22, "false", "count:22")]
    [InlineData(0, 0, "true", "count:0")]
    [InlineData(0, 21, "", "blocked")]
    [InlineData(0, 21, "True", "blocked")]
    public static void FieldsTheShellWouldNotTakeFailTheRead(int status, int count, string blocked, string reason)
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: count, blocked: blocked));
        tools.ToolStatus = status;
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON));

        Assert.Equal(
            expected: @"read\0fields-failed\0" + reason + @"\042\0",
            actual: Read(tools: tools, request: Request(login: "bot"))
        );
        Assert.Equal(expected: "run /bin/rm rm -f /tmp/tmp.fields", actual: tools.Calls[^1]);
        Assert.Equal(expected: JSON + "\0", actual: Encoding.UTF8.GetString(tools.Content!));
    }

    [Theory]
    [InlineData("x", "0")]
    [InlineData("007", "0")]
    [InlineData(" 3", "0")]
    [InlineData("", "0")]
    [InlineData("1234567890", "0")]
    [InlineData("-1", "0")]
    [InlineData("٣", "0")]
    [InlineData("3", "01")]
    [InlineData("3", "x")]
    [InlineData("3", "")]
    public static void RetryValuesThatAreNotPlainNumbersAreRefused(string attempts, string delay)
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));

        Assert.Equal(
            expected: @"read\0refused\0\0\0",
            actual: Read(tools: tools, request: Request(attempts: attempts, delay: delay))
        );
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("mktemp")]
    [InlineData("rm")]
    public static void ACommandBashWouldNotFindIsRefused(string missing)
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.Found.Remove(missing);

        Assert.Equal(expected: @"read\0refused\0\0\0", actual: Read(tools: tools, request: Request()));
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public static void AMissingSleepIsRefusedOnlyWhenTheReadMaySleep()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.Found.Remove("sleep");

        Assert.Equal(
            expected: @"read\0refused\0\0\0",
            actual: Read(tools: tools, request: Request(attempts: "2", delay: "1"))
        );
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON));
        Assert.Equal(
            expected: @"read\0open\0\042\0",
            actual: Read(tools: tools, request: Request(attempts: "1", delay: "1"))
        );
    }

    [Fact]
    public static void AToolThatCannotRunIsRefused()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.Runnable = false;

        Assert.Equal(expected: @"read\0refused\0\0\0", actual: Read(tools: tools, request: Request()));
    }

    [Fact]
    public static void AnotherWorkingDirectoryIsRefused()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.SameDirectory = false;

        Assert.Equal(expected: @"read\0refused\0\0\0", actual: Read(tools: tools, request: Request()));
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public static void APathThatIsNotSetOrNotUtf8IsRefused()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));

        Assert.Equal(
            expected: @"read\0refused\0\0\0",
            actual: Read(tools: tools, request: Request() with { Path = null })
        );
        Assert.Equal(
            expected: @"read\0refused\0\0\0",
            actual: Read(tools: tools, request: Request() with { Path = new byte[] { 0x2f, 0xff } })
        );
        Assert.Equal(
            expected: @"read\0refused\0\0\0",
            actual: Read(tools: tools, request: Request() with { Home = new byte[] { 0x2f, 0xff } })
        );
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public static void AHandBackThatCannotBeMadeIsRefused()
    {
        FakePullRequestReadTools tools = Tools(fields: Fields(count: 21));
        tools.HandedBack = -1;
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: JSON));

        Assert.Equal(expected: @"read\0refused\0\0\0", actual: Read(tools: tools, request: Request()));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("a", 1)]
    [InlineData("a\0", 1)]
    [InlineData("a\0b", 2)]
    [InlineData("\0\0", 2)]
    [InlineData("a\0\0b\0", 3)]
    public static void RecordsAreMapfilesRecords(string bytes, int count)
    {
        Assert.Equal(expected: count, actual: PullRequestRead.Records(Encoding.UTF8.GetBytes(bytes)).Count);
    }

    private static FakePullRequestReadTools Tools(string fields)
    {
        return new() { ToolOutput = Encoding.UTF8.GetBytes(fields) };
    }

    // count NUL-ended fields: the state first, whether Blocked is carried eleventh
    private static string Fields(int count, string state = "OPEN", string blocked = "false")
    {
        return string.Concat(
            Enumerable
                .Range(start: 0, count: count)
                .Select(i =>
                    i switch
                    {
                        0 => state,
                        10 => blocked,
                        _ => "f" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    } + "\0"
                )
        );
    }

    private static PullRequestReadRequest Request(string login = "bot", string attempts = "1", string delay = "0")
    {
        return new(
            Index: 0,
            Number: "5"u8.ToArray(),
            Repository: "acme/r1"u8.ToArray(),
            Login: Encoding.UTF8.GetBytes(login),
            Attempts: Encoding.UTF8.GetBytes(attempts),
            Delay: Encoding.UTF8.GetBytes(delay),
            Command: "/opt/tool"u8.ToArray(),
            McpUrl: "https://mcp.example/mcp"u8.ToArray(),
            Path: "/bin"u8.ToArray(),
            Home: "/home/x"u8.ToArray(),
            Environment: ["A=1"u8.ToArray(), "_=/usr/bin/cat"u8.ToArray(), "B=2"u8.ToArray()]
        );
    }

    private static string Read(FakePullRequestReadTools tools, PullRequestReadRequest request)
    {
        return Encoding
            .UTF8.GetString(new PullRequestRead(tools).Read(request: request, child: 1))
            .Replace(oldValue: "\0", newValue: @"\0", comparisonType: StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> Texts(IReadOnlyList<ReadOnlyMemory<byte>> entries)
    {
        return [.. entries.Select(static e => Encoding.UTF8.GetString(e.Span))];
    }
}
