using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The rest of main's direct pull-request path (slice 124 of ~128 of #252), from the comment reads to the Work block,
// run by the tool's run as the child's bash runs it: each verdict, the records handed back, and the refusals
public sealed class PullRequestRestTests : TestBase
{
    private const string TOOL = "/opt/tool /opt/tool ";

    private const string REVIEW_READ = "nci " + TOOL + "github pr-review-comments --repo acme/r1 --pr 5";

    private const string ISSUE_READ = "nci " + TOOL + "github pr-issue-comments --repo acme/r1 --pr 5";

    private const string GATE = "bci " + TOOL + "discovery pr-ci-gate";

    private const string SETTLED = "dcn " + TOOL + "checks merge-state-allows-settled";

    private const string INVOCATIONS =
        "nci "
        + TOOL
        + "state invocations --session-dir /s --type PullRequest --id 5 --ctype C.UTF-8 --collate C.UTF-8";

    private const string TERMINAL = "bno " + TOOL + "predicate pr-is-terminal";

    private const string SAVED = "cat /s/PullRequest_5.fingerprint";

    private const string FINGERPRINT_FILE = "/s/PullRequest_5.fingerprint";

    private const string COUNTERS_WARNING =
        "warn Skipping PR #5 in acme/r1: could not read its invocation counters - retrying next tick";

    // Every call of a pull request that goes on to the Work block, in bash's order
    private static readonly string[] WorkCalls =
    [
        REVIEW_READ,
        ISSUE_READ,
        "bno " + TOOL + "predicate pr-has-only-passed-checks",
        "mktemp --suffix=.json",
        "write /tmp/f1 ",
        "bcn " + TOOL + "predicate pr-annotate-required-checks --required-file /tmp/f1 --base-requires-checks ",
        "rm -f /tmp/f1",
        "mktemp --suffix=.json",
        "write /tmp/f2 " + RestCases.LOGINS,
        "mktemp --suffix=.json",
        "write /tmp/f3 [\"r\"]",
        "bci " + TOOL + "fingerprint pr --schema-version 4 --trusted-file /tmp/f2 --review-comments-file /tmp/f3",
        "rm -f /tmp/f2 /tmp/f3",
        "rm -f /s/PullRequest_5.unknown_merge_state",
        "mktemp --suffix=.json",
        "write /tmp/f4 " + RestCases.LOGINS,
        "mktemp --suffix=.json",
        "write /tmp/f5 [\"r\"]",
        "mktemp --suffix=.json",
        "write /tmp/f6 [\"i\"]",
        "bci "
            + TOOL
            + "predicate pr-latest-trusted-comment-timestamp --trusted-file /tmp/f4 --review-comments-file /tmp/f5 "
            + "--issue-comments-file /tmp/f6 --exclude-login bot",
        "rm -f /tmp/f4 /tmp/f5 /tmp/f6",
        "bnn " + TOOL + "predicate pr-has-pending-ci-checks",
        "nni " + TOOL + "checks has-running-check-runs --repo acme/r1 --sha abc123",
        "bcn /bin/jq jq -c .headCheckRunsRunning = true",
        "date +%s",
        GATE + " --state-file /s/PullRequest_5.pending_ci --head-sha abc123 --now 1700000000 --timeout-minutes 60",
        "rm -f /s/PullRequest_5.pending_ci",
        SETTLED + " --merge-state CLEAN",
    ];

    [Fact]
    public async Task APullRequestThatChangedGoesOnToTheWorkBlockAsync()
    {
        FakePullRequestRestTools tools = Worked();

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Work),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        Assert.Equal(expected: [.. WorkCalls], actual: tools.Calls);
        Assert.Equal(
            expected:
            [
                Annotated(),
                "[\"r\"]",
                "[\"i\"]",
                string.Empty,
                string.Empty,
                "false",
                "fp1",
                string.Empty,
                "false",
                "CLEAN",
                "false",
                string.Empty,
                "0",
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
            ],
            actual: RestCases.Records(tools)
        );
    }

    // Each command gets the child's environment with "_" its path; the GitHub reads the MCP URL assigned before it
    [Fact]
    public async Task EachCommandGetsTheChildsEnvironmentAsync()
    {
        FakePullRequestRestTools tools = Worked();

        _ = await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken());
        Assert.Equal(
            expected: ["ORCHESTRATOR_CFWF_MCP_URL=https://mcp.example/mcp", "LANG=C.UTF-8", "B=2", "_=/opt/tool"],
            actual: Texts(tools.Environments[0])
        );
    }

    // _fetch_pr_comment_list: the read retried GH_ITEM_FETCH_RETRY_ATTEMPTS times, the delay slept between attempts,
    // then main's warning and nothing more
    [Fact]
    public async Task ReviewCommentsThatCannotBeReadSkipTheItemAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: REVIEW_READ, RestCases.Output(status: 1, text: string.Empty));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.ReviewCommentsFailed),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        Assert.Equal(
            expected:
            [
                REVIEW_READ,
                "sleep 2",
                REVIEW_READ,
                "sleep 2",
                REVIEW_READ,
                "warn Failed to fetch review comments for PR #5 in acme/r1 - skipping this item for now",
            ],
            actual: tools.Calls
        );
        Assert.Equal(expected: RestCases.JSON, actual: RestCases.Records(tools)[RestCases.JSON_RECORD]);
    }

    [Fact]
    public async Task IssueCommentsThatCannotBeReadSkipTheItemAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: ISSUE_READ, RestCases.Output(status: 2, text: string.Empty));
        PullRequestRestRequest request = RestCases.Request() with { Attempts = "1"u8.ToArray() };

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.IssueCommentsFailed),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: request,
                read: RestCases.Read(),
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Equal(
            expected:
            [
                REVIEW_READ,
                ISSUE_READ,
                "warn Failed to fetch issue comments for PR #5 in acme/r1 - skipping this item for now",
            ],
            actual: tools.Calls
        );
    }

    // The tool's fingerprint failing, or printing nothing: main's die, its reason handed back
    [Theory]
    [InlineData(1, "fp1\n")]
    [InlineData(0, "")]
    [InlineData(0, "\n")]
    public async Task AFingerprintThatCannotBeComputedDiesAsync(int status, string printed)
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: "bci " + TOOL + "fingerprint pr", RestCases.Output(status: status, text: printed));

        Assert.Equal(
            expected: @"rest\0died\0fingerprint\09\0",
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        Assert.Equal(expected: "rm -f /tmp/f2 /tmp/f3", actual: tools.Calls[^1]);
    }

    // [ -f ] && cat: the saved fingerprint read only when the file is there, kept as $(...) keeps it
    [Fact]
    public async Task TheSavedFingerprintIsReadWhenItIsThereAsync()
    {
        FakePullRequestRestTools tools = Worked().Answer(start: SAVED, RestCases.Output(status: 0, text: "fp0\n\n"));
        tools.Files[FINGERPRINT_FILE] = "fp0"u8.ToArray();

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Work),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        Assert.Contains(expected: SAVED, collection: tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Equal(expected: "fp0", actual: RestCases.Records(tools)[RestCases.SAVED_FINGERPRINT_RECORD]);
    }

    // An UNKNOWN merge state whose branch is behind its base is taken as BEHIND, with main's line
    [Fact]
    public async Task AnUnknownMergeStateBehindItsBaseIsBehindAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(
                start: "nci " + TOOL + "github branch-behind-by --repo acme/r1 --base main --head feat/x",
                RestCases.Output(status: 0, text: "3\n")
            );
        PullRequestOpenRead read = RestCases.Read((RestCases.MERGE_STATE_FIELD, "UNKNOWN"));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Work),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: RestCases.Request(),
                read: read,
                cancellationToken: this.CancellationToken()
            )
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            "date +%s",
            "nci " + TOOL + "github branch-behind-by --repo acme/r1 --base main --head feat/x",
            "rm -f /s/PullRequest_5.unknown_merge_state",
            "info PR #5 in acme/r1: merge state UNKNOWN and the branch is behind its base - treating as BEHIND",
            SETTLED + " --merge-state BEHIND"
        );
        Assert.Equal(expected: "BEHIND", actual: RestCases.Records(tools)[RestCases.MERGE_STATE_RECORD]);
    }

    // Not behind: the time it was found so is recorded, the session directory made first
    [Fact]
    public async Task AnUnknownMergeStateNotBehindItsBaseIsRecordedAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: "nci " + TOOL + "github branch-behind-by", RestCases.Output(status: 0, text: "0\n"));
        PullRequestOpenRead read = RestCases.Read((RestCases.MERGE_STATE_FIELD, "UNKNOWN"));

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: RestCases.Request(),
            read: read,
            cancellationToken: this.CancellationToken()
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            "mkdir -p /s",
            "write /s/PullRequest_5.unknown_merge_state 1700000000\n",
            SETTLED + " --merge-state UNKNOWN"
        );
    }

    [Fact]
    public async Task PendingChecksDeferThePullRequestAsync()
    {
        FakePullRequestRestTools tools = Worked().Answer(start: GATE, RestCases.Output(status: 0, text: "pending\n"));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.CiPending),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            GATE,
            "info PR #5 in acme/r1: CI checks pending - deferring",
            "dci& " + TOOL + "discord item-field --field waiting-fields"
        );
        Assert.DoesNotContain(
            expected: SETTLED + " --merge-state CLEAN",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // pending-restart: the head and the time saved, and the checks pending
    [Fact]
    public async Task APendingRestartSavesTheHeadAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: GATE, RestCases.Output(status: 0, text: "pending-restart\n"));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.CiPending),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            GATE,
            "mkdir -p /s",
            "write /s/PullRequest_5.pending_ci abc123 1700000000\n",
            "info PR #5 in acme/r1: CI checks pending - deferring"
        );
    }

    [Fact]
    public async Task ChecksPendingPastTheTimeoutBlockThePullRequestAsync()
    {
        FakePullRequestRestTools tools = Worked().Answer(start: GATE, RestCases.Output(status: 0, text: "timed-out\n"));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.CiPending),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            "info PR #5 in acme/r1: CI checks pending past 60-minute timeout - blocking",
            "ino /opt/tool /opt/tool github-api pr edit 5 --repo acme/r1 --add-label Blocked",
            "iin /opt/tool /opt/tool github-api pr comment 5 --repo acme/r1 --body CI checks have been pending for over 60 minutes. "
                + "Blocking this PR until a human investigates.",
            INVOCATIONS,
            "rm -f /s/PullRequest_5.pending_ci"
        );
    }

    // A gate the shell cannot read: the tool's warning, then main's, and the item skipped
    [Theory]
    [InlineData("")]
    [InlineData("Clear\n")]
    [InlineData("clear\n\n")]
    public async Task AGateTheShellCannotReadSkipsTheItemAsync(string printed)
    {
        FakePullRequestRestTools tools = Worked().Answer(start: GATE, RestCases.Output(status: 0, text: printed));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.CiUnknown),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        Assert.Equal(
            expected: "warn Failed to determine whether the CI checks of PR #5 in acme/r1 are pending - skipping this item for now",
            actual: tools.Calls[^1]
        );
    }

    [Fact]
    public async Task ASettledPullRequestNeedsNoAgentAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: SETTLED, RestCases.Output(status: 0, text: string.Empty));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Settled),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            SETTLED + " --merge-state CLEAN",
            TERMINAL + " --review-pipeline-finished false",
            "info PR #5 in acme/r1: settled (ready to merge, nothing failed/pending) - no agent needed",
            "dci& " + TOOL + "discord item-field --field waiting-fields"
        );
        Assert.Equal(expected: "false", actual: RestCases.Records(tools)[RestCases.PIPELINE_FINISHED_RECORD]);
    }

    // Settled but BEHIND: the non-agentic rebase is tried in the Work block
    [Fact]
    public async Task ASettledPullRequestBehindItsBaseGoesOnToTheRebaseAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: SETTLED, RestCases.Output(status: 0, text: string.Empty));
        PullRequestOpenRead read = RestCases.Read((RestCases.MERGE_STATE_FIELD, "BEHIND"));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Work),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: RestCases.Request(),
                read: read,
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Contains(
            expected: "info PR #5 in acme/r1: settled (ready to merge, nothing failed/pending) but BEHIND - trying the "
                + "non-agentic rebase",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // Unchanged and BEHIND, within the idle budget: re-run, the counters handed back
    [Fact]
    public async Task AnUnchangedPullRequestBehindItsBaseIsReRunWithinTheIdleBudgetAsync()
    {
        FakePullRequestRestTools tools = Unchanged("2 1");
        PullRequestOpenRead read = RestCases.Read((RestCases.MERGE_STATE_FIELD, "BEHIND"));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Work),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: RestCases.Request(),
                read: read,
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Equal(
            expected: "info PR #5 in acme/r1 unchanged but BEHIND - re-running (idle budget 1/3)",
            actual: tools.Calls[^1]
        );
        IReadOnlyList<string> records = RestCases.Records(tools);
        Assert.Equal(expected: "1", actual: records[RestCases.IDLE_ADVANCE_RECORD]);
        Assert.Equal(expected: "set", actual: records[RestCases.COUNTED_RECORD]);
        Assert.Equal(expected: "2", actual: records[RestCases.TOTAL_RECORD]);
        Assert.Equal(expected: "1", actual: records[RestCases.IDLE_RECORD]);
    }

    // Exhausted: blocked, the merge state handed back as the answer's detail for main's status
    [Fact]
    public async Task AnUnchangedPullRequestBehindItsBaseIsBlockedOnceTheIdleBudgetIsSpentAsync()
    {
        FakePullRequestRestTools tools = Unchanged("4 3");
        PullRequestOpenRead read = RestCases.Read((RestCases.MERGE_STATE_FIELD, "DIRTY"));

        Assert.Equal(
            expected: @"rest\0idle-exhausted-merge-state\0DIRTY\09\0",
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: RestCases.Request(),
                read: read,
                cancellationToken: this.CancellationToken()
            )
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            INVOCATIONS,
            "info PR #5 in acme/r1: idle budget exhausted while unchanged and DIRTY - blocking",
            "ino /opt/tool /opt/tool github-api pr edit 5 --repo acme/r1 --add-label Blocked"
        );
    }

    [Theory]
    [InlineData("BEHIND")]
    [InlineData("CLEAN")]
    public async Task CountersThatCannotBeReadSkipTheItemAsync(string mergeState)
    {
        FakePullRequestRestTools tools = Unchanged("x")
            .Answer(start: INVOCATIONS, RestCases.Output(status: 2, text: string.Empty));
        tools.Answer(start: TERMINAL, RestCases.Output(status: 1, text: string.Empty));
        PullRequestOpenRead read = RestCases.Read((RestCases.MERGE_STATE_FIELD, mergeState));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.CountersUnknown),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: RestCases.Request(),
                read: read,
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Equal(expected: COUNTERS_WARNING, actual: tools.Calls[^1]);
        Assert.Equal(
            expected: "warn /opt/tool state invocations failed (exit 2); taking its answer as unknown",
            actual: tools.Calls[^2]
        );
    }

    // Counters the tool printed that are not numbers: unknown, the item skipped (not taken as within the budget)
    [Fact]
    public async Task CountersThatAreNotNumbersSkipTheItemAsync()
    {
        FakePullRequestRestTools tools = Unchanged("x y");
        PullRequestOpenRead read = RestCases.Read((RestCases.MERGE_STATE_FIELD, "BEHIND"));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.CountersUnknown),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: RestCases.Request(),
                read: read,
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Equal(expected: COUNTERS_WARNING, actual: tools.Calls[^1]);
    }

    // Unchanged, not terminal, within the budget: re-invoked to advance the next phase
    [Fact]
    public async Task AnUnchangedPullRequestIsReInvokedToAdvanceTheNextPhaseAsync()
    {
        FakePullRequestRestTools tools = Unchanged("2 1")
            .Answer(start: TERMINAL, RestCases.Output(status: 1, text: string.Empty));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Work),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        Assert.Equal(
            expected: "info PR #5 in acme/r1 unchanged - re-invoking to advance the next workflow phase",
            actual: tools.Calls[^1]
        );
        Assert.Equal(expected: "1", actual: RestCases.Records(tools)[RestCases.IDLE_ADVANCE_RECORD]);
    }

    // Unchanged and the budget spent: the block for the reason found first; the review request from the read's
    // changes-requested field (true, false, or neither: the predicate's exit status then)
    [Theory]
    [InlineData(0, "false", 1, "idle-exhausted-failure", "a failed required check")]
    [InlineData(1, "true", 1, "idle-exhausted-review", "an unaddressed review request")]
    [InlineData(1, "", 1, "idle-exhausted-review", "an unaddressed review request")]
    [InlineData(1, "false", 0, "idle-exhausted-comment", "an unaddressed trusted comment")]
    [InlineData(1, "false", 1, "idle-exhausted", "no known blocking reason")]
    public async Task AnUnchangedPullRequestWithItsBudgetSpentIsBlockedAsync(
        int failed,
        string review,
        int comment,
        string verdict,
        string reason
    )
    {
        FakePullRequestRestTools tools = Unchanged("4 3")
            .Answer(
                start: "bno " + TOOL + "predicate pr-has-failed-required-check",
                RestCases.Output(status: failed, text: string.Empty)
            )
            .Answer(
                start: "bno " + TOOL + "predicate pr-has-unaddressed-review-request",
                RestCases.Output(status: 0, text: string.Empty)
            );
        PullRequestOpenRead read = RestCases.Read((RestCases.CHANGES_REQUESTED_FIELD, review));

        if (comment == 0)
        {
            // an unaddressed trusted comment: newer than any the agent saw
            tools.Answer(
                start: "bci " + TOOL + "predicate pr-latest-trusted-comment-timestamp",
                RestCases.Output(status: 0, text: "2026-01-02T00:00:00Z\n")
            );
            tools.Answer(start: TERMINAL, RestCases.Output(status: 1, text: string.Empty));
            tools.Answer(start: INVOCATIONS, RestCases.Output(status: 0, text: "4 3"));
        }

        Assert.Equal(
            expected: RestCases.Answer(verdict),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: RestCases.Request(),
                read: read,
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Contains(
            expected: "info PR #5 in acme/r1: idle budget exhausted with " + reason + " - blocking",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "ino /opt/tool /opt/tool github-api pr edit 5 --repo acme/r1 --add-label Blocked",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // Before anything that changes anything ran: refused, nothing run
    [Theory]
    [InlineData("no PATH")]
    [InlineData("other directory")]
    [InlineData("other files")]
    [InlineData("other settings")]
    [InlineData("no curl")]
    [InlineData("no tool")]
    [InlineData("session not writable")]
    [InlineData("state not writable")]
    [InlineData("attempts not plain")]
    [InlineData("total cap not plain")]
    [InlineData("unknown collation")]
    [InlineData("a local in the environment")]
    [InlineData("a function shadowing curl")]
    [InlineData("options not the count")]
    public async Task APathTheRunCannotTakeAsBashWouldIsRefusedAsync(string situation)
    {
        FakePullRequestRestTools tools = Worked();
        PullRequestRestRequest request = Refusing(tools: tools, situation: situation);

        Assert.Equal(
            expected: @"rest\0refused\0\0\0",
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: request,
                read: RestCases.Read(),
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Empty(tools.Calls);
    }

    // A name one of the path's functions declares local or sets (pr_ci_gate's gate, get_trusted_logins' cache, the
    // predicates' status, _wf_gh_read's arguments, the notice payloads' fields...): a command bash runs while it is set
    // sees bash's value, so refused, nothing run
    [Theory]
    [InlineData("_PR_CI_GATE=clear")]
    [InlineData("_TRUSTED_LOGINS_JSON=[]")]
    [InlineData("answer_rc=1")]
    [InlineData("dotnet_logins=x")]
    [InlineData("err=x")]
    [InlineData("head_sha=x")]
    [InlineData("index=1")]
    [InlineData("option=x")]
    [InlineData("outcome=x")]
    [InlineData("overall=x")]
    [InlineData("progress=x")]
    [InlineData("type=x")]
    [InlineData("value=x")]
    public async Task ANameAFunctionOnThePathSetsInTheEnvironmentIsRefusedAsync(string entry)
    {
        FakePullRequestRestTools tools = Worked();
        PullRequestRestRequest request = RestCases.Request() with
        {
            Environment = ["LANG=C.UTF-8"u8.ToArray(), Encoding.UTF8.GetBytes(entry)],
        };

        Assert.Equal(
            expected: @"rest\0refused\0\0\0",
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: request,
                read: RestCases.Read(),
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Empty(tools.Calls);
    }

    // A NUL in what a command printed before anything was written: bash would warn with lib's line, so refused
    [Fact]
    public async Task ANulBeforeTheFirstWriteRefusesAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: REVIEW_READ, RestCases.Output(status: 0, text: "[\"r\0\"]\n"));

        Assert.Equal(
            expected: @"rest\0refused\0\0\0",
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
    }

    // After a write it is dropped, as bash drops it
    [Fact]
    public async Task ANulAfterTheFirstWriteIsDroppedAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: SETTLED, RestCases.Output(status: 0, text: string.Empty))
            .Answer(
                start: "dci& " + TOOL + "discord item-field --field waiting-fields",
                RestCases.Output(status: 0, text: "T\0\tb\n")
            );

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Settled),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
    }

    // The state handed back could not be made: refused when nothing was written, else the verdict with no descriptor,
    // which the child takes as unusable (never running the path again)
    [Fact]
    public async Task StateThatCannotBeHandedBackIsNeverAnAnswerToRunThePathAgainAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: GATE, RestCases.Output(status: 0, text: "pending-restart\n"));
        tools.HandBackDescriptor = -1;

        Assert.Equal(
            expected: @"rest\0ci-pending\0\0\0",
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );

        FakePullRequestRestTools quiet = Worked()
            .Answer(start: REVIEW_READ, RestCases.Output(status: 1, text: string.Empty));
        quiet.HandBackDescriptor = -1;
        PullRequestRestRequest once = RestCases.Request() with { Attempts = "1"u8.ToArray() };

        Assert.Equal(
            expected: @"rest\0refused\0\0\0",
            actual: await RestCases.TakeAsync(
                tools: quiet,
                request: once,
                read: RestCases.Read(),
                cancellationToken: this.CancellationToken()
            )
        );
    }

    private static PullRequestRestRequest Refusing(FakePullRequestRestTools tools, string situation)
    {
        PullRequestRestRequest request = RestCases.Request();

        switch (situation)
        {
            case "no PATH":
                return request with { Path = null };
            case "other directory":
                tools.SameDirectory = false;

                return request;
            case "other files":
                tools.SameFiles = false;

                return request;
            case "other settings":
                tools.Settings = false;

                return request;
            case "no curl":
                _ = tools.Found.Remove("curl");

                return request;
            case "no tool":
                tools.Runnable = false;

                return request;
            case "session not writable":
                tools.Directories[RestCases.SESSION] = false;

                return request;
            case "state not writable":
                tools.Directories[RestCases.STATE] = false;

                return request;
            case "attempts not plain":
                return request with { Attempts = "03"u8.ToArray() };
            case "total cap not plain":
                return request with { MaxTotalInvocations = "x"u8.ToArray() };
            case "unknown collation":
                return request with { Collation = "tr_TR.UTF-8"u8.ToArray() };
            case "a local in the environment":
                return request with { Environment = ["LANG=C.UTF-8"u8.ToArray(), "count=1"u8.ToArray()] };
            case "a function shadowing curl":
                return request with { Environment = ["BASH_FUNC_curl%%=() {  :\n}"u8.ToArray()] };
            default:
                return request with { OptionCount = "2"u8.ToArray() };
        }
    }

    // The answers of a pull request that goes on to the Work block, the time 1700000000
    private static FakePullRequestRestTools Worked()
    {
        FakePullRequestRestTools tools = RestCases.Baseline(RestCases.Tools());

        return tools.Answer(
            start: "bcn /bin/jq jq -c .headCheckRunsRunning = true",
            RestCases.Output(status: 0, text: Annotated() + "\n")
        );
    }

    // As Worked, the fingerprint the one saved, and the counters the tool reads
    private static FakePullRequestRestTools Unchanged(string counters)
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: SAVED, RestCases.Output(status: 0, text: "fp1"))
            .Answer(start: INVOCATIONS, RestCases.Output(status: 0, text: counters));
        tools.Files[FINGERPRINT_FILE] = "fp1"u8.ToArray();

        return tools;
    }

    private static string Annotated()
    {
        return "{\"number\":5,\"requiredChecks\":[],\"headCheckRunsRunning\":true}";
    }

    private static IReadOnlyList<string> Texts(IReadOnlyList<ReadOnlyMemory<byte>> entries)
    {
        return [.. entries.Select(static e => Encoding.UTF8.GetString(e.Span))];
    }
}
