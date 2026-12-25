using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The Discord blocked notice of main's direct pull-request path (slice 122 of ~128): notify_discord_blocked_item's
// marker test, gh's pr view, the tool's field, slice and priority reads, board_substatus_for_item's board reads, the
// payload, the webhooks, mkdir and the marker, with lib's warning lines held until the payload command runs
public sealed class PullRequestBlockedNoticeTests : TestBase
{
    private const string TOOL = "/opt/tool /opt/tool ";

    private const string MARKER = "/s d/PullRequest_5.blocked";

    private const string VIEW = "capture /bin/gh gh pr view 5 --repo acme/r1 --json title,labels,comments";

    private const string TITLE = "here " + TOOL + "discord item-field --field title";

    private const string TITLE_SLICE = "here " + TOOL + "discord slice --max-length 240";

    private const string LABELS = "here " + TOOL + "discord item-field --field labels";

    private const string PRIORITY = "here " + TOOL + "checks priority-for-labels";

    private const string REASON = "here " + TOOL + "discord item-field --field last-comment-body";

    private const string REASON_SLICE = "here " + TOOL + "discord slice --max-length 900";

    private const string PAGE = "capture /bin/gh gh api graphql -f query=query($p:ID!,$cursor:String)";

    private const string CARD = "capture /bin/gh gh api graphql -f query=query($o:String!,$n:String!,$i:Int!)";

    // started as a command of the process substitution bash reads the listing's page from (SIGINT and SIGQUIT ignored)
    private const string STATUSES = "async " + TOOL + "discovery board-item-statuses";

    private const string CARD_READ = "input " + TOOL + "discovery board-item-card --project-id P1";

    private const string CURL =
        "discard /bin/curl curl --silent --fail --max-time 5 -H Content-Type: application/json -d {\"embeds\":[]} ";

    private const string MAKE_DIRECTORY = "run /bin/mkdir mkdir -p /s d";

    private const string NO_REASON =
        "No reason found in the automation's own comments - check the item's labels and comment history on GitHub.";

    private static readonly string[] Checks = ["test-f " + MARKER, "exists " + MARKER, "dir /s d"];

    private static readonly string[] Reads = [VIEW, TITLE, TITLE_SLICE, LABELS, PRIORITY];

    private static readonly string[] Reasons = [REASON, REASON_SLICE];

    // No board: every read, the payload with what they gave, each webhook's curl, mkdir and the marker
    [Fact]
    public static void TheNoticeIsPostedAsBashPostsIt()
    {
        FakePullRequestBlockedNoticeTools tools = new();

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                .. Checks,
                .. Reads,
                .. Reasons,
                Payload(title: "A title", priority: "High", substatus: "Unknown", reason: "why"),
                CURL + "https://h/1",
                CURL + "https://h/2",
                MAKE_DIRECTORY,
                "write " + MARKER,
            ],
            actual: tools.Calls
        );
        Assert.Equal(
            expected:
            [
                "{\"title\":\"t\"}",
                "A title",
                "{\"title\":\"t\"}",
                "[{\"name\":\"High\"}]",
                "{\"title\":\"t\"}",
                "why",
            ],
            actual: tools.Inputs
        );
        Assert.Equal(
            expected: ["A=1", "_=/bin/gh"],
            actual: tools.Environments[0].Select(static e => Encoding.UTF8.GetString(e.Span)).ToArray()
        );
        Assert.Equal(
            expected: ["A=1", "_=/opt/tool"],
            actual: tools.Environments[1].Select(static e => Encoding.UTF8.GetString(e.Span)).ToArray()
        );
    }

    // No webhook, or the marker already there: notify_discord_blocked_item returns at once
    [Fact]
    public static void WithoutAWebhookNothingRuns()
    {
        FakePullRequestBlockedNoticeTools tools = new();

        Assert.Equal(
            expected: @"blocked-notice\0skipped\0",
            actual: Take(tools: tools, request: Request() with { Webhooks = ReadOnlyMemory<byte>.Empty })
        );
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public static void AMarkerAlreadyThereSkipsTheNotice()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Files.Add(MARKER);

        Assert.Equal(expected: @"blocked-notice\0skipped\0", actual: Take(tools));
        Assert.Equal(expected: ["test-f " + MARKER], actual: tools.Calls);
    }

    // The redirection would fail with an error line naming lib/discord's path and line: bash posts it
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public static void AMarkerTheRedirectionCouldNotOpenIsRefused(bool occupied, bool directory)
    {
        FakePullRequestBlockedNoticeTools tools = new();

        if (occupied)
        {
            tools.Existing.Add(MARKER);
        }

        if (!directory)
        {
            tools.Directories.Clear();
        }

        Assert.Equal(expected: @"blocked-notice\0refused\0", actual: Take(tools));
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("capture", StringComparison.Ordinal)
        );
    }

    // Empty answers take bash's defaults: the item's type and number, [] and the fixed reason; a failed read is empty
    [Fact]
    public static void EmptyFieldsTakeBashsDefaults()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Texts["discord item-field --field title"] = FakePullRequestBlockedNoticeTools.Output(3, "ignored");
        tools.Texts["discord item-field --field labels"] = FakePullRequestBlockedNoticeTools.Output(0, "\n\n");
        tools.Texts["discord item-field --field last-comment-body"] = FakePullRequestBlockedNoticeTools.Output(0, "");

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                "{\"title\":\"t\"}",
                "PullRequest #5",
                "{\"title\":\"t\"}",
                "[]",
                "{\"title\":\"t\"}",
                NO_REASON,
            ],
            actual: tools.Inputs
        );
    }

    // A slice the tool fails leaves the text empty
    [Fact]
    public static void AFailedSliceIsEmpty()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Texts["discord slice --max-length 240"] = FakePullRequestBlockedNoticeTools.Output(1, "x");

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools));
        Assert.Contains(
            expected: Payload(title: string.Empty, priority: "High", substatus: "Unknown", reason: "why"),
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // A NUL in a discord read is dropped by a $(...) whose warning goes to the caller's /dev/null
    [Fact]
    public static void ANulInADiscordReadIsDropped()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Texts["discord item-field --field title"] = FakePullRequestBlockedNoticeTools.Output(0, "A\0B\n");

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools));
        Assert.Equal(expected: "AB", actual: tools.Inputs[1]);
    }

    // _checks_tool_answers: 0 the answer, 1 Undefined, anything else a warning (held until the payload command) too
    [Theory]
    [InlineData(0, "Urgent\n", "Urgent", false)]
    [InlineData(1, "Low", "Undefined", false)]
    [InlineData(2, "Low", "Undefined", true)]
    [InlineData(127, "", "Undefined", true)]
    public static void ThePriorityIsTheChecksAnswer(int status, string printed, string priority, bool warned)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Texts["checks priority-for-labels"] = FakePullRequestBlockedNoticeTools.Output(status, printed);

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools));
        IReadOnlyList<string> warning = warned
            ? ["warn /opt/tool checks priority-for-labels failed (exit " + Number(status) + ")"]
            : [];
        Assert.Equal(
            expected:
            [
                .. Checks,
                .. Reads,
                .. Reasons,
                .. warning,
                Payload(title: "A title", priority: priority, substatus: "Unknown", reason: "why"),
            ],
            actual: tools.Calls.Take(Checks.Length + Reads.Length + Reasons.Length + warning.Count + 1),
            comparer: StringComparer.Ordinal
        );
    }

    // What bash's $(...) would warn about, naming lib's path and line, or text bash matches patterns on that is not
    // UTF-8: only reads have run, nothing has been printed, so bash posts it
    [Theory]
    [InlineData("view")]
    [InlineData("checks")]
    [InlineData("title")]
    [InlineData("checks-utf8")]
    public static void AReadBashWouldWarnAboutIsRefused(string read)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Texts["checks priority-for-labels"] = FakePullRequestBlockedNoticeTools.Output(2, "x");

        switch (read)
        {
            case "view":
                tools.GitHub.Clear();
                tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{\0}"));

                break;
            case "checks":
                tools.Texts["checks priority-for-labels"] = FakePullRequestBlockedNoticeTools.Output(0, "Hi\0gh");

                break;
            case "title":
                tools.Texts["discord item-field --field title"] = new(
                    Status: 0,
                    Started: true,
                    Output: new byte[] { 0x41, 0xff }
                );

                break;
            default:
                tools.Texts["checks priority-for-labels"] = new(Status: 0, Started: true, Output: new byte[] { 0xc3 });

                break;
        }

        Assert.Equal(expected: @"blocked-notice\0refused\0", actual: Take(tools));
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("warn", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("read", StringComparison.Ordinal)
        );
    }

    // gh not found: its message on the /dev/null, the JSON empty
    [Fact]
    public static void WithoutGhTheItemJsonIsEmpty()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Found.Remove("gh");

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools));
        Assert.Equal(expected: string.Empty, actual: tools.Inputs[0]);
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("capture", StringComparison.Ordinal)
        );
    }

    // The payload command failing: its two warnings, nothing posted and no marker
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(126)]
    public static void APayloadTheToolDoesNotBuildIsNotPosted(int status)
    {
        FakePullRequestBlockedNoticeTools tools = new()
        {
            Payload = FakePullRequestBlockedNoticeTools.Output(status, "x"),
        };

        Assert.Equal(expected: @"blocked-notice\0unbuilt\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                "warn /opt/tool discord payload blocked-item failed (exit " + Number(status) + ")",
                "warn Discord: failed to build blocked payload for PullRequest #5",
            ],
            actual: tools.Calls.Skip(Checks.Length + Reads.Length + Reasons.Length + 1),
            comparer: StringComparer.Ordinal
        );
    }

    // A payload bash's $(...) would warn about after the payload command wrote to stderr: no answer bash can take
    [Fact]
    public static void APayloadHoldingANulFails()
    {
        FakePullRequestBlockedNoticeTools tools = new()
        {
            Payload = FakePullRequestBlockedNoticeTools.Output(0, "{\0}"),
        };

        Assert.Equal(expected: @"blocked-notice\0failed\0", actual: Take(tools));
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("discard", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("write", StringComparison.Ordinal)
        );
    }

    // A payload that is not UTF-8 is posted as bash posts it: its $(...) keeps the bytes, and it splits the status off
    // at the last dot, which no byte of a multibyte character is
    [Fact]
    public static void APayloadThatIsNotUtf8IsPostedAsItIs()
    {
        FakePullRequestBlockedNoticeTools tools = new()
        {
            Payload = new(Status: 0, Started: true, Output: new byte[] { 0x7b, 0x22, 0xff, 0x2e, 0x22, 0x7d, 0x0a }),
        };

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                "discard /bin/curl curl --silent --fail --max-time 5 -H Content-Type: application/json -d {\"\ufffd.\"} https://h/1",
                "discard /bin/curl curl --silent --fail --max-time 5 -H Content-Type: application/json -d {\"\ufffd.\"} https://h/2",
                MAKE_DIRECTORY,
                "write " + MARKER,
            ],
            actual: tools.Calls.Skip(tools.Calls.Count - 4),
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("warn", StringComparison.Ordinal)
        );
    }

    // _discord_post: a failed target warned about by its position when there are more, the marker written anyway
    [Theory]
    [InlineData("https://h/1", "1", "warn Discord webhook notification failed")]
    [InlineData(
        " https://h/1\thttps://h/2\nhttps://h/3 ",
        "0 1 0",
        "warn Discord webhook notification failed (target 2 of 3)"
    )]
    public static void AFailedWebhookIsWarnedAbout(string webhooks, string statuses, string warning)
    {
        FakePullRequestBlockedNoticeTools tools = new();

        foreach (string status in statuses.Split(' '))
        {
            tools.Posts.Enqueue(int.Parse(status, CultureInfo.InvariantCulture));
        }

        Assert.Equal(
            expected: @"blocked-notice\0posted\0",
            actual: Take(tools: tools, request: Request() with { Webhooks = Encoding.UTF8.GetBytes(webhooks) })
        );
        Assert.Contains(expected: warning, collection: tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Equal(expected: "write " + MARKER, actual: tools.Calls[^1]);
    }

    // curl and mkdir not found: every target fails, mkdir is not run, the marker is still written
    [Fact]
    public static void WithoutCurlOrMkdirEveryTargetFails()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Found.Remove("curl");
        tools.Found.Remove("mkdir");

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                "warn Discord webhook notification failed (target 1 of 2)",
                "warn Discord webhook notification failed (target 2 of 2)",
                "write " + MARKER,
            ],
            actual: tools.Calls.Skip(Checks.Length + Reads.Length + Reasons.Length + 1),
            comparer: StringComparer.Ordinal
        );
    }

    // The board's listing fetched this tick and bash's cache holding the option id: no board command, the first name in
    // bash's order with that id
    [Theory]
    [InlineData("o2", "AI Review")]
    [InlineData("o9", "Unknown")]
    [InlineData("", "Unknown")]
    public static void ACachedOptionIdIsNamedWithoutABoardRead(string option, string name)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        PullRequestBlockedNoticeRequest request = Board() with
        {
            Fetched = "1"u8.ToArray(),
            CachedOption = Encoding.UTF8.GetBytes(option),
            CachedPresence = "present"u8.ToArray(),
        };

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools: tools, request: request));
        Assert.Equal(expected: Checks.Length + Reads.Length + Reasons.Length + 5, actual: tools.Calls.Count);
        Assert.Contains(
            expected: Payload(title: "A title", priority: "High", substatus: name, reason: "why"),
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // fetch_board_item_statuses: each page from gh and the tool's read, the cursor of the one before; the pull request's
    // last entry gives the option id over bash's cached one
    [Fact]
    public static void TheBoardListingIsReadPageByPage()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{\"p\":1}\n"));
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{\"p\":2}"));
        tools.Discovery.Enqueue(Answer("true\nC1\nlisted\nacme/r1/5\to9\nacme/r1/6\to1\n"));
        tools.Discovery.Enqueue(Answer("false\n\nlisted\nacme/r1/5\to2\n"));

        Assert.Equal(
            expected: @"blocked-notice\0posted\0",
            actual: Take(tools: tools, request: Board() with { CachedOption = "o1"u8.ToArray() })
        );
        string[] board =
        [
            .. tools.Calls.Where(static call =>
                call.Contains("graphql", StringComparison.Ordinal)
                || call.Contains("discovery", StringComparison.Ordinal)
            ),
        ];
        Assert.Equal(expected: 4, actual: board.Length);
        Assert.StartsWith(expectedStartString: PAGE, actualString: board[0], comparisonType: StringComparison.Ordinal);
        Assert.EndsWith(
            expectedEndString: " -f p=P1",
            actualString: board[0],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: STATUSES, actual: board[1]);
        Assert.EndsWith(
            expectedEndString: " -f p=P1 -f cursor=C1",
            actualString: board[2],
            comparisonType: StringComparison.Ordinal
        );
        int first = tools.Inputs.IndexOf("{\"p\":1}");
        Assert.Equal(
            expected: ["{\"p\":1}", "{\"p\":2}"],
            actual: tools.Inputs.Skip(first).Take(2),
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: Payload(title: "A title", priority: "High", substatus: "AI Review", reason: "why"),
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // The listing's request failing: the warning (held), then the card read, as the listing gave nothing
    [Fact]
    public static void AFailedListingFallsBackToTheCard()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(1, "{}"));
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{\"card\":1}\n"));
        tools.Discovery.Enqueue(Answer("present\no1\n"));

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools: tools, request: Board()));
        string[] after = [.. tools.Calls.Skip(Checks.Length + Reads.Length)];
        Assert.StartsWith(expectedStartString: PAGE, actualString: after[0], comparisonType: StringComparison.Ordinal);
        Assert.StartsWith(expectedStartString: CARD, actualString: after[1], comparisonType: StringComparison.Ordinal);
        Assert.EndsWith(
            expectedEndString: " -f o=acme -f n=r1 -F i=5",
            actualString: after[1],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: CARD_READ, actual: after[2]);
        Assert.Equal(expected: [REASON, REASON_SLICE], actual: after[3..5]);
        Assert.Equal(expected: "warn fetch_board_item_statuses: GraphQL request failed for acme/r1", actual: after[5]);
        Assert.Equal(
            expected: Payload(title: "A title", priority: "High", substatus: "Ready", reason: "why"),
            actual: after[6]
        );
    }

    // A page claiming more follow but giving no cursor ends the listing: no second page is asked for
    [Fact]
    public static void APageClaimingMoreWithoutACursorEndsTheListing()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{}"));
        tools.Discovery.Enqueue(Answer("true\n\nlisted\nacme/r1/5\to2\n"));

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools: tools, request: Board()));
        Assert.Single(collection: tools.Calls, predicate: static call =>
            call.StartsWith(value: PAGE, comparisonType: StringComparison.Ordinal)
        );
        Assert.Single(collection: tools.Calls, predicate: static call => Is(value: call, name: STATUSES));
        Assert.DoesNotContain(tools.Calls, static call =>
            call.StartsWith(value: CARD, comparisonType: StringComparison.Ordinal)
        );
        Assert.Contains(
            expected: Payload(title: "A title", priority: "High", substatus: "AI Review", reason: "why"),
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // The listing giving the item with no option overrides the cached option, so the card is read
    [Fact]
    public static void AListedItemWithoutAnOptionOverridesTheCachedOne()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{}"));
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{\"card\":1}\n"));
        tools.Discovery.Enqueue(Answer("false\n\nlisted\nacme/r1/5\t\n"));
        tools.Discovery.Enqueue(Answer("present\no2\n"));

        Assert.Equal(
            expected: @"blocked-notice\0posted\0",
            actual: Take(tools: tools, request: Board() with { CachedOption = "o1"u8.ToArray() })
        );
        Assert.Contains(tools.Calls, static call =>
            call.StartsWith(value: CARD, comparisonType: StringComparison.Ordinal)
        );
        Assert.Contains(
            expected: Payload(title: "A title", priority: "High", substatus: "AI Review", reason: "why"),
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // Each curl post runs with _ naming curl, as bash sets it for the command it runs
    [Fact]
    public static void EachPostRunsWithUnderscoreNamingCurl()
    {
        FakePullRequestBlockedNoticeTools tools = new();

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools));
        string[] last = [.. tools.Environments.Select(static e => Encoding.UTF8.GetString(e[^1].Span))];
        Assert.Equal(expected: 2, actual: last.Count(static e => Is(value: e, name: "_=/bin/curl")));
    }

    // An empty page after the first, or one claiming more follow, is warned about
    [Theory]
    [InlineData("true\nC1\nempty\n", "false\n\nempty\n", 2)]
    [InlineData("false\n\nempty\n", "", 0)]
    [InlineData("true\n\nempty\n", "", 1)]
    public static void AnEmptyPageIsWarnedAbout(string first, string second, int warnings)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{}"));
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{}"));
        tools.Discovery.Enqueue(Answer(first));
        tools.Discovery.Enqueue(Answer(second));

        _ = Take(tools: tools, request: Board() with { CachedPresence = "absent"u8.ToArray() });

        Assert.Equal(
            expected: warnings,
            actual: tools.Calls.Count(static call =>
                StringComparer.Ordinal.Equals(
                    x: call,
                    y: "warn fetch_board_item_statuses: board listing for acme/r1 returned an empty page - falling back "
                        + "to per-item reads for misses"
                )
            )
        );
    }

    // _discovery_tool_read: a status other than 0, or an answer its pattern does not match, is warned about and gives
    // nothing
    [Theory]
    [InlineData(3, "", "warn /opt/tool discovery board-item-statuses could not read the response (exit 3)")]
    [InlineData(
        0,
        "maybe\n\nlisted\n",
        "warn /opt/tool discovery board-item-statuses printed an answer the shell cannot read"
    )]
    [InlineData(
        0,
        "true\nC\nlisted\nk\n",
        "warn /opt/tool discovery board-item-statuses printed an answer the shell cannot read"
    )]
    [InlineData(
        0,
        "true\nC\nlisted\n\tv\n",
        "warn /opt/tool discovery board-item-statuses printed an answer the shell cannot read"
    )]
    [InlineData(
        0,
        "true\nC\nlisted\nk\tv\tw\n",
        "warn /opt/tool discovery board-item-statuses printed an answer the shell cannot read"
    )]
    [InlineData(
        0,
        "true\nC\nlisted",
        "warn /opt/tool discovery board-item-statuses printed an answer the shell cannot read"
    )]
    public static void AnAnswerTheShellCannotReadIsWarnedAbout(int status, string answer, string warning)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{}"));
        tools.Discovery.Enqueue(FakePullRequestBlockedNoticeTools.Output(status, answer));

        Assert.Equal(
            expected: @"blocked-notice\0posted\0",
            actual: Take(tools: tools, request: Board() with { CachedPresence = "absent"u8.ToArray() })
        );
        Assert.Equal(
            expected: [warning],
            actual: [.. tools.Calls.Where(static call => call.StartsWith("warn", StringComparison.Ordinal))],
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: 1,
            actual: tools.Calls.Count(static call => call.StartsWith(PAGE, StringComparison.Ordinal))
        );
    }

    // _wf_read_item_card: the option id after the presence line, none for absent, unknown or a present card without one,
    // as the tool prints them (present and its id each on a line; absent and unknown with an empty second line); an
    // answer outside bash's pattern (a newline too many or too few) is warned about and gives none
    [Theory]
    [InlineData("present\no2\n", "AI Review", false)]
    [InlineData("present\n\n", "Unknown", false)]
    [InlineData("absent\n\n", "Unknown", false)]
    [InlineData("unknown\n\n", "Unknown", false)]
    [InlineData("present\no2\n\n", "Unknown", true)]
    [InlineData("present\n\n\n", "Unknown", true)]
    [InlineData("present\no2", "Unknown", true)]
    [InlineData("present\n", "Unknown", true)]
    [InlineData("absent\n", "Unknown", true)]
    public static void TheCardGivesItsOptionId(string answer, string name, bool warned)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "{}"));
        tools.Discovery.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, answer));

        Assert.Equal(
            expected: @"blocked-notice\0posted\0",
            actual: Take(tools: tools, request: Board() with { Fetched = "1"u8.ToArray() })
        );
        Assert.Contains(
            expected: Payload(title: "A title", priority: "High", substatus: name, reason: "why"),
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: warned,
            actual: tools.Calls.Exists(static call =>
                call.EndsWith(
                    " discovery board-item-card printed an answer the shell cannot read",
                    StringComparison.Ordinal
                )
            )
        );
    }

    // A presence bash already knew, or no project: no card read
    [Theory]
    [InlineData("P1", "unknown")]
    [InlineData("", "")]
    public static void NoCardIsReadWhenBashWouldNot(string project, string presence)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        PullRequestBlockedNoticeRequest request = Board() with
        {
            ProjectId = Encoding.UTF8.GetBytes(project),
            Fetched = "1"u8.ToArray(),
            CachedPresence = Encoding.UTF8.GetBytes(presence),
        };

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Take(tools: tools, request: request));
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.Contains("graphql", StringComparison.Ordinal)
        );
    }

    // A NUL in a board read: bash's $(...) would warn; nothing printed yet, so bash posts it
    [Theory]
    [InlineData("page")]
    [InlineData("statuses")]
    [InlineData("card")]
    public static void ANulInABoardReadIsRefused(string read)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        bool card = Is(read, "card");
        tools.GitHub.Enqueue(
            FakePullRequestBlockedNoticeTools.Output(Is(read, "page") ? 1 : 0, Is(read, "statuses") ? "{}" : "{\0}")
        );
        tools.Discovery.Enqueue(FakePullRequestBlockedNoticeTools.Output(0, "false\n\0\nlisted\n"));
        tools.Texts["checks priority-for-labels"] = FakePullRequestBlockedNoticeTools.Output(5, "x");
        PullRequestBlockedNoticeRequest request = card ? Board() with { Fetched = "1"u8.ToArray() } : Board();

        Assert.Equal(expected: @"blocked-notice\0refused\0", actual: Take(tools: tools, request: request));
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("warn", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("card=x")]
    [InlineData("item_json=x")]
    [InlineData("checks_tool_status=0")]
    [InlineData("url_list=x")]
    [InlineData("webhook_url=x")]
    [InlineData("page_listing=x")]
    [InlineData("opt_id=x")]
    [InlineData("urls=x")]
    // and an exported function bash would run in place of gh, curl, mkdir or a builtin
    [InlineData("BASH_FUNC_gh%%=() {  echo fn-gh\n}")]
    [InlineData("BASH_FUNC_curl%%=() {  echo fn-curl\n}")]
    [InlineData("BASH_FUNC_mkdir%%=() {  :\n}")]
    [InlineData("BASH_FUNC_printf%%=() {  :\n}")]
    [InlineData("BASH_FUNC_[%%=() {  :\n}")]
    [InlineData("BASH_FUNC_local%%=() {  :\n}")]
    [InlineData("BASH_FUNC_wait%%=() {  :\n}")]
    [InlineData("BASH_FUNC_.%%=() {  :\n}")]
    public static void AnEnvironmentHoldingAFunctionsVariableIsRefused(string entry)
    {
        FakePullRequestBlockedNoticeTools tools = new();

        Assert.Equal(
            expected: @"blocked-notice\0refused\0",
            actual: Take(tools: tools, request: Request() with { Environment = [Encoding.UTF8.GetBytes(entry)] })
        );
        Assert.Empty(tools.Calls);
    }

    // The tool named without a "/", found on the PATH: bash runs an exported function of that name in its place
    [Theory]
    [InlineData("BASH_FUNC_the-tool%%=() {  :\n}", "refused")]
    [InlineData("BASH_FUNC_the-tooL%%=() {  :\n}", "posted")]
    public static void AFunctionNamedAsTheToolIsRefused(string entry, string verdict)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Found["the-tool"] = "/opt/the-tool";
        PullRequestBlockedNoticeRequest request = Request() with
        {
            Command = "the-tool"u8.ToArray(),
            Environment = [Encoding.UTF8.GetBytes(entry)],
        };

        Assert.Equal(expected: @"blocked-notice\0" + verdict + @"\0", actual: Take(tools: tools, request: request));
    }

    [Theory]
    [InlineData("URL=x")]
    [InlineData("item")]
    [InlineData("=card")]
    [InlineData("BASH_FUNC_card%%=() {  :\n}")]
    [InlineData("BASH_FUNC_gh=x")]
    [InlineData("BASH_FUNC_tool%%=() {  :\n}")]
    [InlineData("BASH_FUNC_%%=x")]
    public static void OtherEntriesAreNotRefused(string entry)
    {
        FakePullRequestBlockedNoticeTools tools = new();

        Assert.Equal(
            expected: @"blocked-notice\0posted\0",
            actual: Take(tools: tools, request: Request() with { Environment = [Encoding.UTF8.GetBytes(entry)] })
        );
    }

    // Options that do not match their count, or a count bash would not print
    [Theory]
    [InlineData("3", "Ready\u001fo1\u001e")]
    [InlineData("1", "Ready\u001fo1")]
    [InlineData("1", "Ready\u001fo1\u001fx\u001e")]
    [InlineData("1", "\u001fo1\u001e")]
    [InlineData("01", "Ready\u001fo1\u001e")]
    [InlineData("", "")]
    [InlineData("1000", "")]
    public static void OptionsThatAreNotAsBashSentThemAreRefused(string count, string options)
    {
        FakePullRequestBlockedNoticeTools tools = new();
        PullRequestBlockedNoticeRequest request = Request() with
        {
            OptionCount = Encoding.UTF8.GetBytes(count),
            Options = Encoding.UTF8.GetBytes(options),
        };

        Assert.Equal(expected: @"blocked-notice\0refused\0", actual: Take(tools: tools, request: request));
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public static void AnythingThatCouldMakeBashsRunDifferIsRefused()
    {
        Assert.Equal(expected: @"blocked-notice\0refused\0", actual: Take(new() { SameDirectory = false }));
        Assert.Equal(expected: @"blocked-notice\0refused\0", actual: Take(new() { SameFiles = false }));
        Assert.Equal(expected: @"blocked-notice\0refused\0", actual: Take(new() { Settings = false }));
        Assert.Equal(expected: @"blocked-notice\0refused\0", actual: Take(new() { Runnable = false }));

        FakePullRequestBlockedNoticeTools tools = new();
        Assert.Equal(
            expected: @"blocked-notice\0refused\0",
            actual: Take(tools: tools, request: Request() with { Path = null })
        );
        Assert.Equal(
            expected: @"blocked-notice\0refused\0",
            actual: Take(tools: tools, request: Request() with { RepositoryFull = new byte[] { 0x61, 0x2f, 0xff } })
        );
        Assert.Empty(tools.Calls);
    }

    // The tool by name, found in PATH as bash finds it; gh, curl and mkdir by name too
    [Fact]
    public static void TheToolNamedWithoutASlashIsSearchedFor()
    {
        FakePullRequestBlockedNoticeTools tools = new();
        tools.Found["credfeto-orchestrator"] = "/usr/bin/credfeto-orchestrator";

        Assert.Equal(
            expected: @"blocked-notice\0posted\0",
            actual: Take(tools: tools, request: Request() with { Command = "credfeto-orchestrator"u8.ToArray() })
        );
        Assert.Equal(
            expected: "here /usr/bin/credfeto-orchestrator credfeto-orchestrator discord item-field --field title",
            actual: tools.Calls[4]
        );

        tools = new();
        Assert.Equal(
            expected: @"blocked-notice\0refused\0",
            actual: Take(tools: tools, request: Request() with { Command = "credfeto-orchestrator"u8.ToArray() })
        );
    }

    private static string Payload(string title, string priority, string substatus, string reason)
    {
        return "read "
            + TOOL
            + "discord payload blocked-item --title Blocked: "
            + title
            + " --url https://github.com/acme/r1/pull/5 --repository acme/r1 --type PullRequest --priority "
            + priority
            + " --substatus "
            + substatus
            + " --reason "
            + reason;
    }

    private static ChildOutput Answer(string text)
    {
        return FakePullRequestBlockedNoticeTools.Output(status: 0, text: text);
    }

    private static string Take(FakePullRequestBlockedNoticeTools tools)
    {
        return Take(tools: tools, request: Request());
    }

    private static string Take(FakePullRequestBlockedNoticeTools tools, PullRequestBlockedNoticeRequest request)
    {
        byte[] answer = new PullRequestBlockedNotice(tools).Take(request: request, child: 1);

        return Encoding
            .UTF8.GetString(answer)
            .Replace(oldValue: "\0", newValue: @"\0", comparisonType: StringComparison.Ordinal);
    }

    private static PullRequestBlockedNoticeRequest Request()
    {
        return new(
            Index: 0,
            Number: "5"u8.ToArray(),
            Repository: "acme/r1"u8.ToArray(),
            RepositoryFull: "acme/r1"u8.ToArray(),
            SessionDirectory: "/s d"u8.ToArray(),
            Command: "/opt/tool"u8.ToArray(),
            Webhooks: "https://h/1 https://h/2"u8.ToArray(),
            ProjectId: ReadOnlyMemory<byte>.Empty,
            Fetched: ReadOnlyMemory<byte>.Empty,
            CachedOption: ReadOnlyMemory<byte>.Empty,
            CachedPresence: ReadOnlyMemory<byte>.Empty,
            OptionCount: "0"u8.ToArray(),
            Options: ReadOnlyMemory<byte>.Empty,
            Path: "/bin"u8.ToArray(),
            Home: "/home/x"u8.ToArray(),
            Environment: ["A=1"u8.ToArray(), "_=/usr/bin/cat"u8.ToArray()]
        );
    }

    // A board whose listing is not fetched yet, with three options, two sharing an id
    private static PullRequestBlockedNoticeRequest Board()
    {
        return Request() with
        {
            ProjectId = "P1"u8.ToArray(),
            OptionCount = "3"u8.ToArray(),
            Options = Encoding.UTF8.GetBytes("Ready\u001fo1\u001eAI Review\u001fo2\u001eLater\u001fo2\u001e"),
        };
    }

    private static bool Is(string value, string name)
    {
        return StringComparer.Ordinal.Equals(x: value, y: name);
    }

    private static string Number(int status)
    {
        return status.ToString(CultureInfo.InvariantCulture);
    }
}
