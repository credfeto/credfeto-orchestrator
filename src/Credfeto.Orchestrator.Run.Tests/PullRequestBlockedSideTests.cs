using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The Blocked side of main's direct pull-request path, less the Discord notice (slice 121 of ~128):
// try_auto_unblock_env_diagnosed_pr's predicate, image read, attempts read, then the cap notice or the attempts write,
// label removal and comment; else main's "is blocked" line and mark_capped_block_for_forgiveness's counters read and
// marker; with lib/state's lines between them, answered with the verdict
public sealed class PullRequestBlockedSideTests : TestBase
{
    private const string TOOL = "/opt/tool /opt/tool ";

    private const string PREDICATE = "input " + TOOL + "predicate pr-env-block-image-sha";

    private const string IMAGE = "quiet " + TOOL + "podman image-sha --image ghcr.io/x/agent:latest";

    private const string LOCALES = " --ctype en_GB.UTF-8 --collate en_GB.UTF-8";

    private const string ATTEMPTS = "read " + TOOL + "state env-unblock-attempts --session-dir /s d --id 5" + LOCALES;

    private const string BLOCKED_LINE = "info PR #5 in acme/r1 is blocked - skipping (not counting as active work)";

    private const string COUNTERS =
        "read " + TOOL + "state invocations --session-dir /s d --type PullRequest --id 5" + LOCALES;

    private const string RUNAWAY =
        "run " + TOOL + "state mark --session-dir /s d --type PullRequest --id 5 --kind runaway-blocked";

    private const string NOTICE_FILE = "test-f /s d/PullRequest_5.env-unblock-cap-notified";

    private const string NOTICE_MARK =
        "run " + TOOL + "state mark --session-dir /s d --type PullRequest --id 5 --kind env-unblock-cap-notified";

    private const string SAVE = "run " + TOOL + "state save-env-unblock-attempts --session-dir /s d --id 5 --total ";

    private const string UNBLOCKED_BODY =
        "Automatically unblocked - this PR was blocked for an environment/infrastructure reason (image sha `abc`), and "
        + "the agent container has since been rebuilt (now `def`). Resuming automatically.";

    private static readonly string[] Blocked = [BLOCKED_LINE, COUNTERS];

    // No environment-block trailer: nothing more of the auto-unblock, the line and the counters read under the caps
    [Fact]
    public static void APullRequestWithoutAnEnvironmentBlockIsBlocked()
    {
        FakePullRequestBlockedSideTools tools = new() { Predicate = FakePullRequestBlockedSideTools.Output(1, "\n\n") };

        Assert.Equal(expected: @"blocked-side\0blocked\0", actual: Take(tools));
        Assert.Equal(expected: [PREDICATE, .. Blocked], actual: tools.Calls);
        Assert.Equal(expected: ["{\"n\":5}"], actual: tools.Inputs);
    }

    // What bash's $(...) would warn about, naming lib's path and line: nothing changed yet, so bash takes the side
    [Fact]
    public static void APredicateOrImageAnswerHoldingANulIsRefused()
    {
        FakePullRequestBlockedSideTools tools = new() { Predicate = FakePullRequestBlockedSideTools.Output(0, "a\0b") };
        Assert.Equal(expected: @"blocked-side\0refused\0", actual: Take(tools));
        Assert.Equal(expected: [PREDICATE], actual: tools.Calls);

        tools = new() { Image = FakePullRequestBlockedSideTools.Output(0, "d\0ef") };
        Assert.Equal(expected: @"blocked-side\0refused\0", actual: Take(tools));
        Assert.Equal(expected: [PREDICATE, IMAGE], actual: tools.Calls);
    }

    // _podman_tool_answers: 0 and 1 are answers, anything else a warning; an answer of 1 or nothing is no sha
    [Theory]
    [InlineData(1, "def\n", false)]
    [InlineData(0, "", false)]
    [InlineData(0, "abc\n\n", false)]
    [InlineData(2, "def", true)]
    [InlineData(3, "", true)]
    [InlineData(125, "", true)]
    [InlineData(127, "", true)]
    [InlineData(137, "", true)]
    public static void AnImageShaThatCannotBeReadOrIsTheSameIsBlocked(int status, string printed, bool warned)
    {
        FakePullRequestBlockedSideTools tools = new()
        {
            Image = FakePullRequestBlockedSideTools.Output(status: status, text: printed),
        };

        Assert.Equal(expected: @"blocked-side\0blocked\0", actual: Take(tools));
        IReadOnlyList<string> warning = warned
            ? ["warn /opt/tool podman image-sha failed (exit " + Number(status) + "); taking its answer as unknown"]
            : [];
        Assert.Equal(expected: [PREDICATE, IMAGE, .. warning, .. Blocked], actual: tools.Calls);
    }

    // current_agent_image_sha tests the tool's output before its caller's $(...) drops the newlines: "\n" is a sha,
    // the empty one, which differs from the trailer's
    [Fact]
    public static void AnImageShaOfNewlinesIsTheEmptySha()
    {
        FakePullRequestBlockedSideTools tools = new() { Image = FakePullRequestBlockedSideTools.Output(0, "\n") };

        Assert.Equal(expected: @"blocked-side\0auto-unblocked\0", actual: Take(tools));
        Assert.Equal(
            expected: "info PR #5 in acme/r1: environment-block image sha abc superseded by  - auto-clearing Blocked "
                + "(attempt 1/3)",
            actual: tools.Calls[4]
        );
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(126)]
    [InlineData(130)]
    public static void AttemptsTheToolGivesNoAnswerForLeaveItBlocked(int status)
    {
        FakePullRequestBlockedSideTools tools = new();
        tools.Reads["env-unblock-attempts"] = FakePullRequestBlockedSideTools.Output(status, "2");

        Assert.Equal(expected: @"blocked-side\0blocked\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                PREDICATE,
                IMAGE,
                ATTEMPTS,
                "warn /opt/tool state env-unblock-attempts failed (exit "
                    + Number(status)
                    + "); taking its answer as unknown",
                "warn PR #5 in acme/r1: could not read how many times Blocked was auto-cleared - leaving it Blocked "
                    + "this tick",
                .. Blocked,
            ],
            actual: tools.Calls
        );
    }

    // bash's test and arithmetic could read them otherwise, or with an error line naming lib/state's path and line:
    // only reads have run, so bash takes the side
    [Theory]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("007")]
    [InlineData("00")]
    [InlineData("3\n")]
    [InlineData(" 3")]
    [InlineData("-1")]
    [InlineData("1e3")]
    [InlineData("1234567890123456789")]
    [InlineData("\u0663")]
    [InlineData("3\0")]
    public static void AttemptsThatAreNotAPlainNumberAreRefused(string printed)
    {
        FakePullRequestBlockedSideTools tools = new();
        tools.Reads["env-unblock-attempts"] = FakePullRequestBlockedSideTools.Output(0, printed);

        Assert.Equal(expected: @"blocked-side\0refused\0", actual: Take(tools));
        Assert.Equal(expected: [PREDICATE, IMAGE, ATTEMPTS], actual: tools.Calls);
    }

    // A status of 1 is an answer too: its output is the count
    [Fact]
    public static void AttemptsAnsweredWithStatusOneAreTheCount()
    {
        FakePullRequestBlockedSideTools tools = new();
        tools.Reads["env-unblock-attempts"] = FakePullRequestBlockedSideTools.Output(1, "2");

        Assert.Equal(expected: @"blocked-side\0auto-unblocked\0", actual: Take(tools));
        Assert.Equal(expected: SAVE + "3", actual: tools.Calls[3]);
    }

    // Under the cap: the count written, the line, the label removal and the resumption comment, its body from cat
    [Fact]
    public static void UnderTheCapThePullRequestIsAutoUnblocked()
    {
        FakePullRequestBlockedSideTools tools = new();
        tools.Reads["env-unblock-attempts"] = FakePullRequestBlockedSideTools.Output(0, "2");

        Assert.Equal(expected: @"blocked-side\0auto-unblocked\0", actual: Take(tools, maxEnvUnblocks: "03"));
        Assert.Equal(
            expected:
            [
                PREDICATE,
                IMAGE,
                ATTEMPTS,
                SAVE + "3",
                "info PR #5 in acme/r1: environment-block image sha abc superseded by def - auto-clearing Blocked "
                    + "(attempt 3/03)",
                "gh-discard /bin/gh gh pr edit 5 --repo acme/r1 --remove-label Blocked",
                "heredoc /bin/cat cat",
                "gh-quiet /bin/gh gh pr comment 5 --repo acme/r1 --body " + UNBLOCKED_BODY,
            ],
            actual: tools.Calls
        );
        Assert.Equal(expected: ["{\"n\":5}", UNBLOCKED_BODY + "\n"], actual: tools.Inputs);
    }

    // save_env_unblock_attempts dies: nothing after it runs
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(127)]
    public static void AnAttemptsCountNotWrittenDies(int status)
    {
        FakePullRequestBlockedSideTools tools = new();
        tools.Writes["save-env-unblock-attempts"] = status;

        Assert.Equal(expected: @"blocked-side\0died\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                PREDICATE,
                IMAGE,
                ATTEMPTS,
                SAVE + "1",
                "warn /opt/tool state save-env-unblock-attempts failed (exit "
                    + Number(status)
                    + "); taking the state change as not made",
            ],
            actual: tools.Calls
        );
    }

    // bash's not-found message for gh goes to the calls' /dev/null; the bodies' cat still runs
    [Fact]
    public static void AMissingGhRunsNothingButTheBodysCat()
    {
        FakePullRequestBlockedSideTools tools = new();
        tools.Found.Remove("gh");

        Assert.Equal(expected: @"blocked-side\0auto-unblocked\0", actual: Take(tools));
        Assert.Equal(expected: "heredoc /bin/cat cat", actual: tools.Calls[^1]);
        Assert.DoesNotContain(collection: tools.Calls, filter: static c =>
            c.StartsWith(value: "gh", comparisonType: StringComparison.Ordinal)
        );
    }

    // At or over the cap, the notice posted once: its marker written first, then the comment
    [Theory]
    [InlineData("3")]
    [InlineData("9")]
    public static void AtTheCapTheNoticeIsPostedOnceThenBlocked(string attempts)
    {
        FakePullRequestBlockedSideTools tools = new();
        tools.Reads["env-unblock-attempts"] = FakePullRequestBlockedSideTools.Output(0, attempts);
        string body =
            "This PR has been auto-unblocked "
            + attempts
            + " times after the agent diagnosed an environment/"
            + "infrastructure failure, but the same failure recurred each time after the container was rebuilt - the "
            + "diagnosis may be wrong (a real code issue, not an environment one). Leaving Blocked for a human to "
            + "investigate; no further automatic unblocking will happen for this PR.";

        Assert.Equal(expected: @"blocked-side\0blocked\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                PREDICATE,
                IMAGE,
                ATTEMPTS,
                NOTICE_FILE,
                "warn PR #5 in acme/r1: environment auto-unblock already attempted "
                    + attempts
                    + " times without the "
                    + "underlying failure clearing - leaving Blocked for a human",
                NOTICE_MARK,
                "heredoc /bin/cat cat",
                "gh-quiet /bin/gh gh pr comment 5 --repo acme/r1 --body " + body,
                .. Blocked,
            ],
            actual: tools.Calls
        );
        Assert.Equal(expected: body + "\n", actual: tools.Inputs[^1]);
    }

    [Fact]
    public static void AtTheCapWithTheNoticeMarkerNothingIsPosted()
    {
        FakePullRequestBlockedSideTools tools = new();
        tools.Reads["env-unblock-attempts"] = FakePullRequestBlockedSideTools.Output(0, "3");
        tools.Files.Add("/s d/PullRequest_5.env-unblock-cap-notified");

        Assert.Equal(expected: @"blocked-side\0blocked\0", actual: Take(tools));
        Assert.Equal(expected: [PREDICATE, IMAGE, ATTEMPTS, NOTICE_FILE, .. Blocked], actual: tools.Calls);
    }

    [Fact]
    public static void AtTheCapANoticeMarkerNotWrittenPostsNothing()
    {
        FakePullRequestBlockedSideTools tools = new();
        tools.Reads["env-unblock-attempts"] = FakePullRequestBlockedSideTools.Output(0, "4");
        tools.Writes["mark env-unblock-cap-notified"] = 1;

        Assert.Equal(expected: @"blocked-side\0blocked\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                PREDICATE,
                IMAGE,
                ATTEMPTS,
                NOTICE_FILE,
                "warn PR #5 in acme/r1: environment auto-unblock already attempted 4 times without the underlying "
                    + "failure clearing - leaving Blocked for a human",
                NOTICE_MARK,
                "warn /opt/tool state mark failed (exit 1); taking the state change as not made",
                "warn Failed to write the env auto-unblock cap notice marker for PR #5: the cap comment is not posted "
                    + "this tick",
                .. Blocked,
            ],
            actual: tools.Calls
        );
    }

    // mark_capped_block_for_forgiveness: the marker at or over either cap, nothing under both
    [Theory]
    [InlineData("0 0", false)]
    [InlineData("9 4", false)]
    [InlineData("10 0", true)]
    [InlineData("010 0", true)]
    [InlineData("11 4", true)]
    [InlineData("0 5", true)]
    [InlineData("3 7", true)]
    [InlineData("10 x", true)]
    [InlineData("10", true)]
    [InlineData("5", true)]
    [InlineData("4", false)]
    public static void TheForgivenessMarkerIsWrittenAtOrOverACap(string counters, bool marked)
    {
        FakePullRequestBlockedSideTools tools = new() { Predicate = FakePullRequestBlockedSideTools.Output(0, "") };
        tools.Reads["invocations"] = FakePullRequestBlockedSideTools.Output(0, counters);

        Assert.Equal(expected: @"blocked-side\0blocked\0", actual: Take(tools));
        IReadOnlyList<string> mark = marked ? [RUNAWAY] : [];
        Assert.Equal(expected: [PREDICATE, .. Blocked, .. mark], actual: tools.Calls);
    }

    // A side bash's test reads (not short-circuited) that is not a plain number: the child runs the forgiveness itself
    [Theory]
    [InlineData("x 0")]
    [InlineData("9 x")]
    [InlineData("1 2 3")]
    [InlineData("")]
    [InlineData(" 9")]
    [InlineData("9 \u0663")]
    [InlineData("9 0\n")]
    [InlineData("9 0\0")]
    public static void CountersBashsTestWouldReadOtherwiseAreLeftToTheChild(string counters)
    {
        FakePullRequestBlockedSideTools tools = new() { Predicate = FakePullRequestBlockedSideTools.Output(0, "") };
        tools.Reads["invocations"] = FakePullRequestBlockedSideTools.Output(0, counters);

        Assert.Equal(expected: @"blocked-side\0blocked-unmarked\0", actual: Take(tools));
        Assert.Equal(expected: [PREDICATE, .. Blocked], actual: tools.Calls);
    }

    [Theory]
    [InlineData("acme/r1", " in acme/r1")]
    [InlineData("", "")]
    public static void CountersTheToolGivesNoAnswerForWriteNoMarker(string repository, string named)
    {
        FakePullRequestBlockedSideTools tools = new() { Predicate = FakePullRequestBlockedSideTools.Output(0, "") };
        tools.Reads["invocations"] = FakePullRequestBlockedSideTools.Output(2, "10 10");

        Assert.Equal(
            expected: @"blocked-side\0blocked\0",
            actual: Take(tools: tools, request: Request() with { Repository = Encoding.UTF8.GetBytes(repository) })
        );
        Assert.Equal(
            expected:
            [
                "warn /opt/tool state invocations failed (exit 2); taking its answer as unknown",
                "warn Could not read the invocation counters of PullRequest #5"
                    + named
                    + ": the runaway-blocked marker is not written this time",
            ],
            actual: [.. tools.Calls.Skip(3)],
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public static void AForgivenessMarkerNotWrittenIsWarnedAbout()
    {
        FakePullRequestBlockedSideTools tools = new() { Predicate = FakePullRequestBlockedSideTools.Output(0, "") };
        tools.Reads["invocations"] = FakePullRequestBlockedSideTools.Output(1, "10 0");
        tools.Writes["mark runaway-blocked"] = 3;

        Assert.Equal(expected: @"blocked-side\0blocked\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                PREDICATE,
                .. Blocked,
                RUNAWAY,
                "warn /opt/tool state mark failed (exit 3); taking the state change as not made",
                "warn Failed to write runaway-blocked marker for PullRequest #5 in acme/r1: invocation budget will not "
                    + "auto-reset once a human clears the Blocked label",
            ],
            actual: tools.Calls
        );
    }

    // Each command gets the child's environment with "_" its path; the locale options are the shell's effective ones
    [Fact]
    public static void EachCommandGetsTheChildsEnvironmentWithItsPath()
    {
        FakePullRequestBlockedSideTools tools = new();

        _ = Take(tools);

        string[] paths = ["/opt/tool", "/opt/tool", "/opt/tool", "/opt/tool", "/bin/gh", "/bin/cat", "/bin/gh"];
        Assert.Equal(expected: paths.Length, actual: tools.Environments.Count);

        for (int i = 0; i < paths.Length; ++i)
        {
            Assert.Equal(expected: ["LANG=en_GB.UTF-8", "_=" + paths[i], "B=2"], actual: Texts(tools.Environments[i]));
        }
    }

    [Theory]
    [InlineData("LC_ALL=C|LC_CTYPE=C.UTF-8|LANG=en_GB.UTF-8", "C", "C")]
    [InlineData("LC_ALL=|LC_CTYPE=C.UTF-8|LANG=en_GB.UTF-8", "C.UTF-8", "en_GB.UTF-8")]
    [InlineData("LC_COLLATE=POSIX|LANG=", "", "POSIX")]
    [InlineData("A=1", "", "")]
    public static void TheLocaleOptionsAreTheShellsEffectiveOnes(string environment, string ctype, string collate)
    {
        FakePullRequestBlockedSideTools tools = new() { Predicate = FakePullRequestBlockedSideTools.Output(0, "") };
        IReadOnlyList<ReadOnlyMemory<byte>> entries =
        [
            .. environment.Split('|').Select(static e => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(e)),
        ];

        _ = Take(tools: tools, request: Request() with { Environment = entries });

        Assert.EndsWith(
            expectedEndString: " --ctype " + ctype + " --collate " + collate,
            actualString: tools.Calls[2],
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static void ACommandNameIsFoundInThePath()
    {
        FakePullRequestBlockedSideTools tools = new() { Predicate = FakePullRequestBlockedSideTools.Output(0, "") };
        tools.Found["credfeto-orchestrator"] = "/usr/local/bin/credfeto-orchestrator";

        _ = Take(tools: tools, request: Request() with { Command = "credfeto-orchestrator"u8.ToArray() });

        Assert.Equal(
            expected: "input /usr/local/bin/credfeto-orchestrator credfeto-orchestrator predicate "
                + "pr-env-block-image-sha",
            actual: tools.Calls[0]
        );
    }

    // Nothing run: a command bash would not find (cat's missing message would name lib/state's path and line)
    [Theory]
    [InlineData("tool")]
    [InlineData("cat")]
    [InlineData("unrunnable")]
    public static void ACommandBashWouldNotFindIsRefused(string missing)
    {
        FakePullRequestBlockedSideTools tools = new() { Runnable = !Is(missing, "unrunnable") };
        tools.Found.Remove(missing);
        PullRequestBlockedSideRequest request = Is(missing, "tool")
            ? Request() with
            {
                Command = "nowhere"u8.ToArray(),
            }
            : Request();

        Assert.Equal(expected: @"blocked-side\0refused\0", actual: Take(tools: tools, request: request));
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("directory")]
    [InlineData("files")]
    [InlineData("settings")]
    public static void AChildThatDiffersFromThisProcessIsRefused(string differs)
    {
        FakePullRequestBlockedSideTools tools = new()
        {
            SameDirectory = !Is(differs, "directory"),
            SameFiles = !Is(differs, "files"),
            Settings = !Is(differs, "settings"),
        };

        Assert.Equal(expected: @"blocked-side\0refused\0", actual: Take(tools));
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("", "10", "5")]
    [InlineData("3", "x", "5")]
    [InlineData("3", "10", "-1")]
    [InlineData("3 ", "10", "5")]
    [InlineData("3", "1234567890123456789", "5")]
    [InlineData("\u0663", "10", "5")]
    public static void ACapThatIsNotAPlainNumberIsRefused(string maxEnvUnblocks, string maxTotal, string maxIdle)
    {
        FakePullRequestBlockedSideTools tools = new();

        Assert.Equal(
            expected: @"blocked-side\0refused\0",
            actual: Take(tools: tools, maxEnvUnblocks: maxEnvUnblocks, maxTotal: maxTotal, maxIdle: maxIdle)
        );
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public static void APathThatIsNotSetOrNotUtf8IsRefused()
    {
        FakePullRequestBlockedSideTools tools = new();

        Assert.Equal(
            expected: @"blocked-side\0refused\0",
            actual: Take(tools: tools, request: Request() with { Path = null })
        );
        Assert.Equal(
            expected: @"blocked-side\0refused\0",
            actual: Take(tools: tools, request: Request() with { Home = new byte[] { 0x2f, 0xff } })
        );
        Assert.Empty(tools.Calls);
    }

    // A variable one of the side's functions declares local, or sets, would reach bash's commands with its value
    [Theory]
    [InlineData("item_id=7")]
    [InlineData("blocked_sha=x")]
    [InlineData("current_sha=x")]
    [InlineData("attempts=1")]
    [InlineData("cap_notice_marker=x")]
    [InlineData("pr_json=x")]
    [InlineData("json=x")]
    [InlineData("sha=x")]
    [InlineData("name=x")]
    [InlineData("files=x")]
    [InlineData("podman_tool_output=x")]
    [InlineData("stderr_mode=x")]
    [InlineData("total_cap=x")]
    [InlineData("idle_var=x")]
    [InlineData("ENV_UNBLOCK_ATTEMPTS=0")]
    [InlineData("PR_INVOCATION_TOTAL=0")]
    [InlineData("PR_INVOCATION_IDLE=0")]
    public static void AnEnvironmentHoldingAFunctionsVariableIsRefused(string entry)
    {
        FakePullRequestBlockedSideTools tools = new();

        Assert.Equal(
            expected: @"blocked-side\0refused\0",
            actual: Take(tools: tools, request: Request() with { Environment = [Encoding.UTF8.GetBytes(entry)] })
        );
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("items=7")]
    [InlineData("SHA=x")]
    [InlineData("sha")]
    [InlineData("=sha")]
    [InlineData("BASH_FUNC_json%%=() {  :\n}")]
    public static void OtherEntriesAreNotRefused(string entry)
    {
        FakePullRequestBlockedSideTools tools = new();

        Assert.Equal(
            expected: @"blocked-side\0auto-unblocked\0",
            actual: Take(tools: tools, request: Request() with { Environment = [Encoding.UTF8.GetBytes(entry)] })
        );
    }

    private static string Take(
        FakePullRequestBlockedSideTools tools,
        string maxEnvUnblocks = "3",
        string maxTotal = "10",
        string maxIdle = "5"
    )
    {
        PullRequestBlockedSideRequest request = Request() with
        {
            MaxEnvUnblocks = Encoding.UTF8.GetBytes(maxEnvUnblocks),
            MaxTotal = Encoding.UTF8.GetBytes(maxTotal),
            MaxIdle = Encoding.UTF8.GetBytes(maxIdle),
        };

        return Take(tools: tools, request: request);
    }

    private static string Take(FakePullRequestBlockedSideTools tools, PullRequestBlockedSideRequest request)
    {
        byte[] json = "{\"n\":5}"u8.ToArray();
        byte[] answer = new PullRequestBlockedSide(tools).Take(request: request, json: json, child: 1);

        return Encoding
            .UTF8.GetString(answer)
            .Replace(oldValue: "\0", newValue: @"\0", comparisonType: StringComparison.Ordinal);
    }

    private static PullRequestBlockedSideRequest Request()
    {
        return new(
            Index: 0,
            Number: "5"u8.ToArray(),
            Repository: "acme/r1"u8.ToArray(),
            SessionDirectory: "/s d"u8.ToArray(),
            Command: "/opt/tool"u8.ToArray(),
            Image: "ghcr.io/x/agent:latest"u8.ToArray(),
            MaxEnvUnblocks: "3"u8.ToArray(),
            MaxTotal: "10"u8.ToArray(),
            MaxIdle: "5"u8.ToArray(),
            Path: "/bin"u8.ToArray(),
            Home: "/home/x"u8.ToArray(),
            Environment: ["LANG=en_GB.UTF-8"u8.ToArray(), "_=/usr/bin/cat"u8.ToArray(), "B=2"u8.ToArray()]
        );
    }

    private static bool Is(string value, string name)
    {
        return StringComparer.Ordinal.Equals(x: value, y: name);
    }

    private static string Number(int status)
    {
        return status.ToString(CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<string> Texts(IReadOnlyList<ReadOnlyMemory<byte>> entries)
    {
        return [.. entries.Select(static e => Encoding.UTF8.GetString(e.Span))];
    }
}
