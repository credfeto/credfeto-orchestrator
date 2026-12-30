using System;
using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The waiting notice's round progress (slice 124 of ~128; jq, grep and sed in this process since slice 131): the round
// count jq made of the comments, and AI Coverage's summary grep and sed made of the branch's COVERAGE.md
public sealed class PullRequestRestRoundsTests : TestBase
{
    private const string TOOL = FakePullRequestRestTools.TOOL + " " + FakePullRequestRestTools.TOOL + " ";

    private const string GATE = "bci " + TOOL + "discovery pr-ci-gate";

    private const string PAYLOAD = "nci " + TOOL + "discord payload work-item";

    private const string FIELDS = TOOL + "discord item-field --field waiting-fields";

    private const string COMMENTS = TOOL + "discord item-field --field comments";

    private const string SHOW = "icn /bin/git git -C /w/acme/r1/repo show origin/feat/x:COVERAGE.md";

    private const string COVERAGE = "| **Overall (Line)** | **91.5%** |\n| **Overall (Branch)** | **80%** |\n";

    // The comments holding the status's marker, counted
    [Theory]
    [InlineData("[{\"body\":\"Code review round: 1\"},{\"body\":\"x\"},{\"body\":\"Code review round: 2\"}]", "2")]
    [InlineData("[]", "0")]
    [InlineData("[{\"body\":5}]", "0")]
    [InlineData("{\"a\":{\"body\":\"Code review round: 1\"}}", "1")]
    public async Task TheRoundIsTheCountOfTheMarkedCommentsAsync(string comments, string count)
    {
        FakePullRequestRestTools tools = Waiting(comments);

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: Request(option: "AI Review"),
            read: RestCases.Read(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Contains(
            expectedSubstring: " --substatus AI Review (round " + count + " of 15) ",
            actualString: Payload(tools),
            comparisonType: StringComparison.Ordinal
        );
    }

    // AI Coverage adds what grep and sed found in the branch's COVERAGE.md, in the request's locale
    [Theory]
    [InlineData("C.UTF-8", COVERAGE, "AI Coverage (round 0 of 4, Line 91.5%, Branch 80%)")]
    [InlineData("C", COVERAGE, "AI Coverage (round 0 of 4, Line 91.5%, Branch 80%)")]
    [InlineData("fr_FR.UTF-8", COVERAGE, "AI Coverage (round 0 of 4, Line 91.5%, Branch 80%)")]
    [InlineData("C.UTF-8", "no table\n", "AI Coverage (round 0 of 4)")]
    [InlineData("C.UTF-8", "**Overall (\u00e9)** | **1%**", "AI Coverage (round 0 of 4, \u00e9 1%)")]
    public async Task TheCoverageSummaryIsAddedAsync(string locale, string content, string substatus)
    {
        FakePullRequestRestTools tools = Covered(content);
        PullRequestRestRequest request = Request(option: "AI Coverage") with
        {
            Environment = [System.Text.Encoding.UTF8.GetBytes("LANG=" + locale)],
        };

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: request,
            read: RestCases.Read(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Contains(
            expectedSubstring: " --substatus " + substatus + " ",
            actualString: Payload(tools),
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(tools.Calls, static call =>
            call.Contains(value: "/bin/grep", comparisonType: StringComparison.Ordinal)
            || call.Contains(value: "/bin/sed", comparisonType: StringComparison.Ordinal)
            || call.Contains(value: "/bin/jq", comparisonType: StringComparison.Ordinal)
        );
    }

    // A label that is not UTF-8: left out in a UTF-8 locale, kept in C and in a locale the tool does not know (glibc's
    // C for one that is not installed); LC_ALL over LANG
    [Theory]
    [InlineData("C.UTF-8", "AI Coverage (round 0 of 4, x 2%)")]
    [InlineData("C", "AI Coverage (round 0 of 4, \ufffd 1%, x 2%)")]
    [InlineData("fr_FR.UTF-8", "AI Coverage (round 0 of 4, \ufffd 1%, x 2%)")]
    public async Task ALabelThatIsNotUtf8DependsOnTheLocaleAsync(string locale, string substatus)
    {
        FakePullRequestRestTools tools = Covered(Latin1Content());
        PullRequestRestRequest request = Request(option: "AI Coverage") with
        {
            Environment =
            [
                "LANG=C.UTF-8"u8.ToArray(),
                "LC_CTYPE=C.UTF-8"u8.ToArray(),
                System.Text.Encoding.UTF8.GetBytes("LC_ALL=" + locale),
            ],
        };

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: request,
            read: RestCases.Read(),
            cancellationToken: this.CancellationToken()
        );

        // The fake shows the byte that is not UTF-8 as U+FFFD
        Assert.Contains(
            expectedSubstring: " --substatus " + substatus + " ",
            actualString: Payload(tools),
            comparisonType: StringComparison.Ordinal
        );
    }

    private static FakePullRequestRestTools Waiting(string comments)
    {
        return RestCases
            .Baseline(RestCases.Tools())
            .Answer(start: GATE, RestCases.Output(status: 0, text: "pending\n"))
            .Answer(start: PAYLOAD, RestCases.Output(status: 0, text: "{\"p\":1}\n"))
            .Answer(start: "dci& " + FIELDS, RestCases.Output(status: 0, text: "A title\tfeat/x\n"))
            .Answer(start: "dci " + COMMENTS, RestCases.Output(status: 0, text: comments + "\n"));
    }

    private static FakePullRequestRestTools Covered(string content)
    {
        return Covered(System.Text.Encoding.UTF8.GetBytes(content));
    }

    private static FakePullRequestRestTools Covered(byte[] content)
    {
        FakePullRequestRestTools tools = Waiting("[]")
            .Answer(start: SHOW, new ChildOutput(Status: 0, Started: true, Output: content));
        tools.Directories["/w/acme/r1/repo/.git"] = true;

        return tools;
    }

    private static byte[] Latin1Content()
    {
        return [.. "**Overall ("u8, 0xFF, .. ")** | **1%**\n**Overall (x)** | **2%**\n"u8];
    }

    private static PullRequestRestRequest Request(string option)
    {
        return RestCases.Request() with
        {
            WorkItemWebhooks = "hook-a"u8.ToArray(),
            Fetched = "1"u8.ToArray(),
            CachedOptionId = "OPT_X"u8.ToArray(),
            OptionCount = "1"u8.ToArray(),
            Options = System.Text.Encoding.UTF8.GetBytes(option + "\u001fOPT_X\u001e"),
        };
    }

    private static string Payload(FakePullRequestRestTools tools)
    {
        return tools.Calls.Single(call => call.StartsWith(value: PAYLOAD, comparisonType: StringComparison.Ordinal));
    }
}
