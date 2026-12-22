using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The Blocked step of main's direct pull-request path for a pull request not carrying Blocked (slice 120 of ~127):
// reset_pr_invocation_counts_if_capped's state marker, live label check, state clear and save-invocations, then the
// re-arm's three state clears, with lib/state's warnings between them, answered with the verdict
public sealed class PullRequestBlockedTests : TestBase
{
    private const string STATE = "/opt/tool /opt/tool state ";

    private const string ITEM = " --session-dir /s d --type PullRequest --id 5";

    private const string MARKER = "read " + STATE + "marker" + ITEM + " --kind runaway-blocked";

    private const string LABELS =
        "pipeline /bin/gh gh pr view 5 --repo acme/r1 --json labels --jq [.labels[].name] | index(\"Blocked\") != null"
        + " | /bin/grep grep -q ^false$";

    private const string CLEAR_MARKER = "run " + STATE + "clear" + ITEM + " --kind runaway-blocked";

    private const string SAVE = "run " + STATE + "save-invocations" + ITEM + " --total 0 --idle 0";

    private static readonly string[] Rearm =
    [
        "run " + STATE + "clear" + ITEM + " --kind blocked",
        "run " + STATE + "clear" + ITEM + " --kind env-unblocks",
        "run " + STATE + "clear" + ITEM + " --kind env-unblock-cap-notified",
    ];

    [Fact]
    public static void APullRequestWhoseFieldsSayBlockedIsBlockedWithNothingRun()
    {
        FakePullRequestBlockedTools tools = new() { SameDirectory = false };

        Assert.Equal(expected: @"blocked\0blocked\0", actual: Take(tools: tools, request: Request(), blocked: true));
        Assert.Empty(tools.Calls);
    }

    // No runaway-blocked marker: nothing to reset, the re-arm only
    [Fact]
    public static void WithoutTheMarkerOnlyTheRearmRuns()
    {
        FakePullRequestBlockedTools tools = new() { Marker = 1 };

        Assert.Equal(expected: @"blocked\0unblocked\0", actual: Take(tools: tools, request: Request()));
        Assert.Equal(expected: [MARKER, .. Rearm], actual: tools.Calls);
    }

    [Fact]
    public static void AMarkedPullRequestConfirmedUnblockedIsResetThenRearmed()
    {
        FakePullRequestBlockedTools tools = new() { Marker = 0, PipelineStatus = 0 };

        Assert.Equal(expected: @"blocked\0unblocked\0", actual: Take(tools: tools, request: Request()));
        Assert.Equal(expected: [MARKER, LABELS, CLEAR_MARKER, SAVE, .. Rearm], actual: tools.Calls);
    }

    // grep's status is the pipeline's: anything but a line "false" is still Blocked, nothing more run
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(126)]
    [InlineData(141)]
    public static void ALiveCheckThatDoesNotConfirmItIsStillBlocked(int status)
    {
        FakePullRequestBlockedTools tools = new() { Marker = 0, PipelineStatus = status };

        Assert.Equal(expected: @"blocked\0still-blocked\0", actual: Take(tools: tools, request: Request()));
        Assert.Equal(expected: [MARKER, LABELS], actual: tools.Calls);
    }

    // bash's own not-found message for gh goes to the 2>/dev/null of the call: grep reads nothing
    [Fact]
    public static void AMissingGhIsAnEmptyLeftSide()
    {
        FakePullRequestBlockedTools tools = new() { Marker = 0 };
        tools.Found.Remove("gh");

        Assert.Equal(expected: @"blocked\0still-blocked\0", actual: Take(tools: tools, request: Request()));
        Assert.Equal(expected: "pipeline - | /bin/grep grep -q ^false$", actual: tools.Calls[1]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(125)]
    [InlineData(126)]
    [InlineData(127)]
    [InlineData(130)]
    [InlineData(137)]
    public static void AMarkerTheToolGivesNoAnswerForIsUnknown(int status)
    {
        FakePullRequestBlockedTools tools = new() { Marker = status };

        Assert.Equal(expected: @"blocked\0unknown\0", actual: Take(tools: tools, request: Request()));
        Assert.Equal(
            expected:
            [
                MARKER,
                "warn /opt/tool state marker failed (exit " + Number(status) + "); taking its answer as unknown",
            ],
            actual: tools.Calls
        );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(126)]
    [InlineData(127)]
    [InlineData(143)]
    public static void AMarkerNotRemovedIsUnknownWithNothingReset(int status)
    {
        FakePullRequestBlockedTools tools = new() { Marker = 0, PipelineStatus = 0 };
        tools.Writes["clear runaway-blocked"] = status;

        Assert.Equal(expected: @"blocked\0unknown\0", actual: Take(tools: tools, request: Request()));
        Assert.Equal(
            expected:
            [
                MARKER,
                LABELS,
                CLEAR_MARKER,
                "warn /opt/tool state clear failed (exit " + Number(status) + "); taking the state change as not made",
                "warn PullRequest #5 in acme/r1: could not remove its runaway-blocked marker, so its invocation budget "
                    + "is not reset this tick",
            ],
            actual: tools.Calls
        );
    }

    // As lib/state words it, with " in" and the repository only when there is one
    [Fact]
    public static void WithoutARepositoryTheWarningNamesNone()
    {
        FakePullRequestBlockedTools tools = new() { Marker = 0, PipelineStatus = 0 };
        tools.Writes["clear runaway-blocked"] = 1;

        _ = Take(tools: tools, request: Request() with { Repository = Array.Empty<byte>() });

        Assert.Equal(
            expected: "warn PullRequest #5: could not remove its runaway-blocked marker, so its invocation budget is "
                + "not reset this tick",
            actual: tools.Calls[^1]
        );
    }

    // save_pr_invocation_counts dies: nothing after it runs, and the child dies as bash did
    [Theory]
    [InlineData(1)]
    [InlineData(127)]
    [InlineData(130)]
    public static void CountersNotWrittenDie(int status)
    {
        FakePullRequestBlockedTools tools = new() { Marker = 0, PipelineStatus = 0 };
        tools.Writes["save-invocations"] = status;

        Assert.Equal(expected: @"blocked\0died\0", actual: Take(tools: tools, request: Request()));
        Assert.Equal(
            expected:
            [
                MARKER,
                LABELS,
                CLEAR_MARKER,
                SAVE,
                "warn /opt/tool state save-invocations failed (exit "
                    + Number(status)
                    + "); taking the state change as not made",
            ],
            actual: tools.Calls
        );
    }

    // Each re-arm clear is asked whatever the one before did, each failure warned about
    [Fact]
    public static void TheRearmGoesOnPastFailures()
    {
        FakePullRequestBlockedTools tools = new() { Marker = 1 };
        tools.Writes["clear blocked"] = 1;
        tools.Writes["clear env-unblocks"] = 126;
        tools.Writes["clear env-unblock-cap-notified"] = 2;

        Assert.Equal(expected: @"blocked\0unblocked\0", actual: Take(tools: tools, request: Request()));
        Assert.Equal(
            expected:
            [
                MARKER,
                Rearm[0],
                "warn /opt/tool state clear failed (exit 1); taking the state change as not made",
                Rearm[1],
                "warn /opt/tool state clear failed (exit 126); taking the state change as not made",
                Rearm[2],
                "warn /opt/tool state clear failed (exit 2); taking the state change as not made",
            ],
            actual: tools.Calls
        );
    }

    // Each command gets the child's environment with "_" its path
    [Fact]
    public static void EachCommandGetsTheChildsEnvironmentWithItsPath()
    {
        FakePullRequestBlockedTools tools = new() { Marker = 0, PipelineStatus = 0 };

        _ = Take(tools: tools, request: Request());

        Assert.Equal(expected: ["A=1", "_=/opt/tool", "B=2"], actual: Texts(tools.Environments[0]));
        Assert.Equal(expected: ["A=1", "_=/bin/gh", "B=2"], actual: Texts(tools.Environments[1]));
        Assert.Equal(expected: ["A=1", "_=/bin/grep", "B=2"], actual: Texts(tools.Environments[2]));
        Assert.All(collection: tools.Environments.Skip(3), action: static e =>
            Assert.Equal(expected: ["A=1", "_=/opt/tool", "B=2"], actual: Texts(e))
        );
    }

    // A command name without a "/" is the one bash finds in PATH, run under the name it was given
    [Fact]
    public static void ACommandNameIsFoundInThePath()
    {
        FakePullRequestBlockedTools tools = new() { Marker = 1 };
        tools.Found["credfeto-orchestrator"] = "/usr/local/bin/credfeto-orchestrator";

        _ = Take(tools: tools, request: Request() with { Command = "credfeto-orchestrator"u8.ToArray() });

        Assert.StartsWith(
            expectedStartString: "read /usr/local/bin/credfeto-orchestrator credfeto-orchestrator state marker ",
            actualString: tools.Calls[0],
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static void ACommandBashWouldNotFindIsRefused()
    {
        FakePullRequestBlockedTools tools = new() { Runnable = false };
        Assert.Equal(expected: @"blocked\0refused\0", actual: Take(tools: tools, request: Request()));

        tools = new();
        Assert.Equal(
            expected: @"blocked\0refused\0",
            actual: Take(tools: tools, request: Request() with { Command = "nowhere"u8.ToArray() })
        );

        tools = new();
        tools.Found.Remove("grep");
        Assert.Equal(expected: @"blocked\0refused\0", actual: Take(tools: tools, request: Request()));
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("directory")]
    [InlineData("files")]
    [InlineData("settings")]
    public static void AChildThatDiffersFromThisProcessIsRefused(string differs)
    {
        FakePullRequestBlockedTools tools = new()
        {
            SameDirectory = !StringComparer.Ordinal.Equals(x: differs, y: "directory"),
            SameFiles = !StringComparer.Ordinal.Equals(x: differs, y: "files"),
            Settings = !StringComparer.Ordinal.Equals(x: differs, y: "settings"),
        };

        Assert.Equal(expected: @"blocked\0refused\0", actual: Take(tools: tools, request: Request()));
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public static void APathThatIsNotSetOrNotUtf8IsRefused()
    {
        FakePullRequestBlockedTools tools = new();

        Assert.Equal(
            expected: @"blocked\0refused\0",
            actual: Take(tools: tools, request: Request() with { Path = null })
        );
        Assert.Equal(
            expected: @"blocked\0refused\0",
            actual: Take(tools: tools, request: Request() with { Path = new byte[] { 0x2f, 0xff } })
        );
        Assert.Equal(
            expected: @"blocked\0refused\0",
            actual: Take(tools: tools, request: Request() with { Home = new byte[] { 0x2f, 0xff } })
        );
        Assert.Empty(tools.Calls);
    }

    // A variable one of the step's functions declares local would reach bash's commands with the function's value
    [Theory]
    [InlineData("item_id=7")]
    [InlineData("item_type=x")]
    [InlineData("item_repo=")]
    [InlineData("marker_status=1")]
    [InlineData("kind=x")]
    [InlineData("query=x")]
    [InlineData("text=x")]
    [InlineData("status=x")]
    [InlineData("state_tool_output=x")]
    [InlineData("state_tool_status=x")]
    [InlineData("orchestrator_cmd_args=x")]
    [InlineData("gh_noun=x")]
    [InlineData("command=x")]
    [InlineData("total=x")]
    [InlineData("idle=x")]
    public static void AnEnvironmentHoldingAFunctionsLocalIsRefused(string entry)
    {
        FakePullRequestBlockedTools tools = new();

        Assert.Equal(
            expected: @"blocked\0refused\0",
            actual: Take(
                tools: tools,
                request: Request() with
                {
                    Environment = ["A=1"u8.ToArray(), Encoding.UTF8.GetBytes(entry)],
                }
            )
        );
        Assert.Empty(tools.Calls);
    }

    // Names that are not those variables, or not variables at all, are passed on
    [Theory]
    [InlineData("item_ids=7")]
    [InlineData("KIND=x")]
    [InlineData("kind")]
    [InlineData("=kind")]
    [InlineData("BASH_FUNC_status%%=() {  :\n}")]
    public static void OtherEntriesAreNotRefused(string entry)
    {
        FakePullRequestBlockedTools tools = new();

        Assert.Equal(
            expected: @"blocked\0unblocked\0",
            actual: Take(tools: tools, request: Request() with { Environment = [Encoding.UTF8.GetBytes(entry)] })
        );
    }

    private static string Take(
        FakePullRequestBlockedTools tools,
        PullRequestBlockedRequest request,
        bool blocked = false
    )
    {
        return Encoding
            .UTF8.GetString(new PullRequestBlocked(tools).Take(request: request, blocked: blocked, child: 1))
            .Replace(oldValue: "\0", newValue: @"\0", comparisonType: StringComparison.Ordinal);
    }

    private static PullRequestBlockedRequest Request()
    {
        return new(
            Index: 0,
            Number: "5"u8.ToArray(),
            Repository: "acme/r1"u8.ToArray(),
            SessionDirectory: "/s d"u8.ToArray(),
            Command: "/opt/tool"u8.ToArray(),
            Path: "/bin"u8.ToArray(),
            Home: "/home/x"u8.ToArray(),
            Environment: ["A=1"u8.ToArray(), "_=/usr/bin/cat"u8.ToArray(), "B=2"u8.ToArray()]
        );
    }

    private static string Number(int status)
    {
        return status.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<string> Texts(IReadOnlyList<ReadOnlyMemory<byte>> entries)
    {
        return [.. entries.Select(static e => Encoding.UTF8.GetString(e.Span))];
    }
}
