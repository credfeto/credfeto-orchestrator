using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The rest of the pull-request path's Discord notices, auto-merge arming and required-checks lookups (slice 124 of
// ~128 of #252), as the child's bash runs them: what is posted where, the dedup records written, and the warnings
public sealed class PullRequestRestNoticesTests : TestBase
{
    private const string TOOL = "/opt/tool /opt/tool ";

    private const string ALLOWS =
        "icn " + TOOL + "github-api repo view acme/r1 --json autoMergeAllowed --jq .autoMergeAllowed";

    private const string GATE = "bci " + TOOL + "discovery pr-ci-gate";

    private const string SETTLED = "dcn " + TOOL + "checks merge-state-allows-settled";

    private const string HEAD = "0123456789abcdef0123456789abcdef01234567";

    private const string PAYLOAD = "nci " + TOOL + "discord payload ";

    private const string CURL = "post ";

    private const string WAITING_STATE = "/st/.work_item_waiting_acme_r1_5.state";

    private const string BOARD_ITEMS = "nci " + TOOL + "github board-items --repo acme/r1";

    private const string BOARD_CARD = "nci " + TOOL + "github board-item-status --repo acme/r1 --pr 5";

    // A waiting notice posts its payload to each webhook and records what it posted (the SHA-256 of what it shows, as
    // lowercase hex, computed in the tool), keyed by the item
    [Fact]
    public async Task AWaitingNoticeIsPostedAndRecordedAsync()
    {
        FakePullRequestRestTools tools = Pending()
            .Answer(start: PAYLOAD + "work-item", RestCases.Output(status: 0, text: "{\"p\":1}\n"));
        PullRequestRestRequest request = RestCases.Request() with { WorkItemWebhooks = "hook-a hook-b"u8.ToArray() };

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.CiPending),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: request,
                read: RestCases.Read(),
                cancellationToken: this.CancellationToken()
            )
        );
        string recorded = System.Text.Encoding.ASCII.GetString(tools.Files[WAITING_STATE]);
        RestCases.AssertOrdered(
            calls: tools.Calls,
            PAYLOAD + "work-item --color 9807270 --title  --url https://github.com/acme/r1/pull/5",
            CURL + "{\"p\":1} hook-a",
            CURL + "{\"p\":1} hook-b",
            "write " + WAITING_STATE + " " + recorded
        );
        Assert.Matches(expectedRegexPattern: "^[0-9a-f]{64}\n$", actualString: recorded);
        Assert.DoesNotContain(tools.Calls, static call => call.Contains("sha256sum", StringComparison.Ordinal));
        Assert.DoesNotContain(tools.Calls, static call => call.Contains("awk", StringComparison.Ordinal));
    }

    // The same notice again: nothing posted
    [Fact]
    public async Task AWaitingNoticeAlreadyPostedIsNotPostedAgainAsync()
    {
        FakePullRequestRestTools first = Pending()
            .Answer(start: PAYLOAD + "work-item", RestCases.Output(status: 0, text: "{\"p\":1}\n"));
        PullRequestRestRequest request = RestCases.Request() with { WorkItemWebhooks = "hook-a"u8.ToArray() };
        _ = await RestCases.TakeAsync(
            tools: first,
            request: request,
            read: RestCases.Read(),
            cancellationToken: this.CancellationToken()
        );
        FakePullRequestRestTools tools = Pending()
            .Answer(start: PAYLOAD + "work-item", RestCases.Output(status: 0, text: "{\"p\":1}\n"));
        tools.Files[WAITING_STATE] = first.Files[WAITING_STATE];

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: request,
            read: RestCases.Read(),
            cancellationToken: this.CancellationToken()
        );
        Assert.DoesNotContain(tools.Calls, static call =>
            call.StartsWith(value: CURL, comparisonType: StringComparison.Ordinal)
        );
    }

    // A different notice than the one recorded: posted again
    [Fact]
    public async Task AWaitingNoticeDifferentFromTheRecordedOneIsPostedAsync()
    {
        FakePullRequestRestTools tools = Pending()
            .Answer(start: PAYLOAD + "work-item", RestCases.Output(status: 0, text: "{\"p\":1}\n"));
        tools.Files[WAITING_STATE] = "0000000000000000000000000000000000000000000000000000000000000000\n"u8.ToArray();
        PullRequestRestRequest request = RestCases.Request() with { WorkItemWebhooks = "hook-a"u8.ToArray() };

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: request,
            read: RestCases.Read(),
            cancellationToken: this.CancellationToken()
        );
        Assert.Contains(tools.Calls, static call =>
            call.StartsWith(value: CURL, comparisonType: StringComparison.Ordinal)
        );
    }

    // No webhook: no notice is built at all past its field reads
    [Fact]
    public async Task NoWebhookPostsNothingAsync()
    {
        FakePullRequestRestTools tools = Pending();

        _ = await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken());
        Assert.DoesNotContain(tools.Calls, static call =>
            call.StartsWith(value: PAYLOAD, comparisonType: StringComparison.Ordinal)
        );
        Assert.DoesNotContain(tools.Calls, static call =>
            call.StartsWith(value: CURL, comparisonType: StringComparison.Ordinal)
        );
    }

    // A settled pull request waiting on a review approval: the hourly needs-approval nudge, then the waiting notice
    [Fact]
    public async Task ASettledPullRequestNeedingApprovalNudgesTheApproversAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: SETTLED, RestCases.Output(status: 0, text: string.Empty))
            .Answer(start: PAYLOAD + "pr-needs-approval", RestCases.Output(status: 0, text: "{\"a\":1}\n"))
            .Answer(
                start: "dcn " + TOOL + "discord item-field --field title",
                RestCases.Output(status: 0, text: "A title\n")
            )
            .Answer(
                start: "dcn " + TOOL + "discord slice --max-length 240",
                RestCases.Output(status: 0, text: "A title\n")
            );
        PullRequestRestRequest request = RestCases.Request() with { ApprovalWebhooks = "hook-c"u8.ToArray() };
        PullRequestOpenRead read = RestCases.Read((RestCases.REVIEW_REQUIRED_FIELD, "true"));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Settled),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: request,
                read: read,
                cancellationToken: this.CancellationToken()
            )
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            PAYLOAD
                + "pr-needs-approval --title Needs Approval: A title --url https://github.com/acme/r1/pull/5 --repository acme/r1",
            CURL + "{\"a\":1} hook-c",
            "write /st/.pr_needs_approval_acme_r1_5.state 1700000000\n",
            "info PR #5 in acme/r1: settled (ready to merge, nothing failed/pending) - no agent needed"
        );
    }

    // Within the hour of the last nudge: not posted again
    [Fact]
    public async Task ANudgeWithinTheHourIsNotPostedAgainAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: SETTLED, RestCases.Output(status: 0, text: string.Empty));
        tools.Files["/st/.pr_needs_approval_acme_r1_5.state"] = "1699999000\n"u8.ToArray();
        PullRequestRestRequest request = RestCases.Request() with { ApprovalWebhooks = "hook-c"u8.ToArray() };
        PullRequestOpenRead read = RestCases.Read((RestCases.REVIEW_REQUIRED_FIELD, "true"));

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: request,
            read: read,
            cancellationToken: this.CancellationToken()
        );
        Assert.DoesNotContain(tools.Calls, static call =>
            call.StartsWith(value: PAYLOAD + "pr-needs-approval", comparisonType: StringComparison.Ordinal)
        );
    }

    // A block posts the blocked notice with the reason to the blocked pull-request webhooks and writes the marker
    [Fact]
    public async Task ABlockPostsTheBlockedNoticeWithItsReasonAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(start: GATE, RestCases.Output(status: 0, text: "timed-out\n"))
            .Answer(start: PAYLOAD + "blocked-item", RestCases.Output(status: 0, text: "{\"b\":1}\n"))
            .Answer(
                start: "dcn " + TOOL + "discord slice --max-length 900",
                RestCases.Output(status: 0, text: "the reason\n")
            );
        PullRequestRestRequest request = RestCases.Request() with { BlockedWebhooks = "hook-b"u8.ToArray() };

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.CiPending),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: request,
                read: RestCases.Read(),
                cancellationToken: this.CancellationToken()
            )
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            "iin /opt/tool /opt/tool github-api pr comment 5 --repo acme/r1 --body CI checks have been pending for over 60 minutes.",
            "icn /opt/tool /opt/tool github-api pr view 5 --repo acme/r1 --json title,labels,comments",
            PAYLOAD + "blocked-item --title Blocked:  --url https://github.com/acme/r1/pull/5",
            CURL + "{\"b\":1} hook-b",
            "mkdir -p /s",
            "write /s/PullRequest_5.blocked blocked\n",
            "rm -f /s/PullRequest_5.pending_ci"
        );
    }

    // The label not confirmed after the retry: the warning, no comment, no notice, the pending state kept
    [Fact]
    public async Task ALabelThatCannotBeConfirmedIsWarnedAboutAsync()
    {
        FakePullRequestRestTools tools = Worked().Answer(start: GATE, RestCases.Output(status: 0, text: "timed-out\n"));
        tools.Labels = "false\n";
        PullRequestRestRequest request = RestCases.Request() with { BlockedWebhooks = "hook-b"u8.ToArray() };

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: request,
            read: RestCases.Read(),
            cancellationToken: this.CancellationToken()
        );
        Assert.Contains(
            expected: "warn Failed to verify Blocked label on PullRequest #5 in acme/r1 after retry",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(tools.Calls, static call =>
            call.StartsWith(
                value: "iin /opt/tool /opt/tool github-api pr comment",
                comparisonType: StringComparison.Ordinal
            )
        );
        Assert.DoesNotContain(
            expected: "rm -f /s/PullRequest_5.pending_ci",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // A settled, finished pull request with no auto-merge request on a repository that allows it: armed, no agent
    [Fact]
    public async Task AMissingAutoMergeIsArmedAsync()
    {
        FakePullRequestRestTools tools = Armable()
            .Answer(
                start: "bcn " + TOOL + "discovery github-response-field --field auto-merge-armed",
                RestCases.Output(status: 0, text: "true\n")
            );

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.AutoMergeArmed),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: Finished(),
                read: Unarmed(),
                cancellationToken: this.CancellationToken()
            )
        );
        RestCases.AssertOrdered(
            calls: tools.Calls,
            ALLOWS,
            "ino /opt/tool /opt/tool github-api pr merge 5 --repo acme/r1 --auto --merge --match-head-commit " + HEAD,
            "icn /opt/tool /opt/tool github-api pr view 5 --repo acme/r1 --json autoMergeRequest",
            "info PR #5 in acme/r1: auto-merge armed after missing auto-merge"
        );
        IReadOnlyList<string> records = RestCases.Records(tools);
        Assert.Equal(expected: "true", actual: records[RestCases.PIPELINE_FINISHED_RECORD]);
        Assert.Equal(expected: "true", actual: records[RestCases.AUTO_MERGE_RECORD]);
    }

    // The board not listed yet this tick: the tool's github board-items read lists the pull request in Human Review
    // (the Status name mapped to its option id), so it is armed as when the listing was cached
    [Fact]
    public async Task TheBoardListingReadThroughTheToolFindsItFinishedAsync()
    {
        FakePullRequestRestTools tools = Armable()
            .Answer(
                start: "bcn " + TOOL + "discovery github-response-field --field auto-merge-armed",
                RestCases.Output(status: 0, text: "true\n")
            )
            .Answer(
                start: BOARD_ITEMS,
                RestCases.Output(status: 0, text: "Issue\tacme/r1/5\tPlanning\nPullRequest\tacme/r1/5\tHuman Review\n")
            );

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.AutoMergeArmed),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: Listable(),
                read: Unarmed(),
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Contains(expected: BOARD_ITEMS, collection: tools.Calls, comparer: StringComparer.Ordinal);
        Assert.DoesNotContain(tools.Calls, static call => call.Contains("graphql", StringComparison.Ordinal));
        Assert.DoesNotContain(tools.Calls, static call => call.StartsWith("warn", StringComparison.Ordinal));
    }

    // The listing failing: warned about, then the pull request's own card read through the tool's github
    // board-item-status read gives its Status
    [Fact]
    public async Task AFailedBoardListingFallsBackToTheCardAsync()
    {
        FakePullRequestRestTools tools = Armable()
            .Answer(
                start: "bcn " + TOOL + "discovery github-response-field --field auto-merge-armed",
                RestCases.Output(status: 0, text: "true\n")
            )
            .Answer(start: BOARD_ITEMS, RestCases.Output(status: 1, text: string.Empty))
            .Answer(start: BOARD_CARD, RestCases.Output(status: 0, text: "present\tHuman Review\n"));

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.AutoMergeArmed),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: Listable(),
                read: Unarmed(),
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Contains(
            expected: "warn fetch_board_item_statuses: board read failed for acme/r1",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(expected: BOARD_CARD, collection: tools.Calls, comparer: StringComparer.Ordinal);
    }

    // A listing the tick cannot read is warned about and lists nothing
    [Fact]
    public async Task ABoardListingTheTickCannotReadIsWarnedAboutAsync()
    {
        FakePullRequestRestTools tools = Armable()
            .Answer(start: BOARD_ITEMS, RestCases.Output(status: 0, text: "PullRequest\tacme/r1/5\n"))
            .Answer(start: BOARD_CARD, RestCases.Output(status: 0, text: "absent\n"));

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: Listable(),
            read: Unarmed(),
            cancellationToken: this.CancellationToken()
        );
        Assert.Contains(
            expected: "warn fetch_board_item_statuses: the board read for acme/r1 printed an answer that cannot be "
                + "read",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    // The re-read after the merge (a write) answering with a NUL: bash's $(...) dropped it (its warning a known
    // difference after the first write), so the discovery read gets the answer without it
    [Fact]
    public async Task AReReadWithANulAfterTheMergeIsReadAsBashsSubstitutionKeptItAsync()
    {
        FakePullRequestRestTools tools = Armable()
            .Answer(
                start: "icn /opt/tool /opt/tool github-api pr view 5 --repo acme/r1 --json autoMergeRequest",
                RestCases.Output(status: 0, text: "{\"autoMergeRequest\":\0{}}\n")
            )
            .Answer(
                start: "bcn " + TOOL + "discovery github-response-field --field auto-merge-armed",
                RestCases.Output(status: 0, text: "true\n")
            );

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.AutoMergeArmed),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: Finished(),
                read: Unarmed(),
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Contains(
            expected: "{\"autoMergeRequest\":{}}\n",
            collection: tools.Inputs,
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(tools.Inputs, static input => input.Contains('\0', StringComparison.Ordinal));
    }

    // The re-read does not confirm it: main's warning, the pipeline taken as not finished, and the terminal check then
    // decides (the predicate here says terminal: settled)
    [Fact]
    public async Task AnAutoMergeThatIsNotConfirmedLeavesThePipelineUnfinishedAsync()
    {
        FakePullRequestRestTools tools = Armable()
            .Answer(
                start: "bcn " + TOOL + "discovery github-response-field --field auto-merge-armed",
                RestCases.Output(status: 0, text: "false\n")
            );

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Settled),
            actual: await RestCases.TakeAsync(
                tools: tools,
                request: Finished(),
                read: Unarmed(),
                cancellationToken: this.CancellationToken()
            )
        );
        Assert.Contains(
            expected: "warn PR #5 in acme/r1: could not arm the missing auto-merge - not settled",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: "false", actual: RestCases.Records(tools)[RestCases.PIPELINE_FINISHED_RECORD]);
    }

    // Where pr_should_arm_missing_auto_merge or arm_missing_auto_merge would not arm it: a repository that does not
    // allow auto-merge, a gated review on a base that does not require checks, a gate the fields cannot tell, a head
    // that is not a commit SHA
    [Theory]
    [InlineData("false\n", "true", HEAD)]
    [InlineData("true\n", "false", HEAD)]
    [InlineData("true\n", "unknown", HEAD)]
    [InlineData("true\n", "true", "XYZ")]
    public async Task AMissingAutoMergeIsNotArmedWhereBashWouldNotArmItAsync(string allowed, string gated, string head)
    {
        FakePullRequestRestTools tools = Armable().Answer(start: ALLOWS, RestCases.Output(status: 0, text: allowed));
        PullRequestOpenRead read = RestCases.Read(
            (RestCases.AUTO_MERGE_UNSET_FIELD, "true"),
            (RestCases.REVIEW_GATED_FIELD, gated),
            (RestCases.HEAD_SHA_FIELD, head)
        );

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: Finished(),
            read: read,
            cancellationToken: this.CancellationToken()
        );
        Assert.DoesNotContain(tools.Calls, static call =>
            call.StartsWith(
                value: "ino /opt/tool /opt/tool github-api pr merge",
                comparisonType: StringComparison.Ordinal
            )
        );
    }

    // The repository's setting cached: not read again
    [Fact]
    public async Task ACachedAutoMergeSettingIsNotReadAgainAsync()
    {
        FakePullRequestRestTools tools = Armable();
        PullRequestRestRequest request = Finished() with { AutoMergeAllowed = "false"u8.ToArray() };

        _ = await RestCases.TakeAsync(
            tools: tools,
            request: request,
            read: Unarmed(),
            cancellationToken: this.CancellationToken()
        );
        Assert.DoesNotContain(expected: ALLOWS, collection: tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Equal(expected: "false", actual: RestCases.Records(tools)[RestCases.AUTO_MERGE_RECORD]);
    }

    // The required checks could not be looked up: the warning, and the failure recorded for the Work block
    [Fact]
    public async Task RequiredChecksThatCannotBeLookedUpAreWarnedAboutAsync()
    {
        FakePullRequestRestTools tools = Worked()
            .Answer(
                start: "bno " + TOOL + "predicate pr-has-only-passed-checks",
                RestCases.Output(status: 1, text: string.Empty)
            )
            .Answer(
                start: "nci " + TOOL + "checks required-check-names",
                RestCases.Output(status: 3, text: string.Empty)
            );

        Assert.Equal(
            expected: RestCases.Answer(PullRequestRest.Work),
            actual: await RestCases.TakeAsync(tools, cancellationToken: this.CancellationToken())
        );
        Assert.Contains(
            expected: "warn Failed to look up the required checks for PR #5: a failed required check cannot be detected this tick",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: "true", actual: RestCases.Records(tools)[RestCases.LOOKUP_FAILED_RECORD]);
    }

    // As PullRequestRestTests' Worked: on to the Work block, the time 1700000000
    private static FakePullRequestRestTools Worked()
    {
        return RestCases.Baseline(RestCases.Tools());
    }

    private static FakePullRequestRestTools Pending()
    {
        return Worked().Answer(start: GATE, RestCases.Output(status: 0, text: "pending\n"));
    }

    // Settled, the repository allowing auto-merge, the review not gated
    private static FakePullRequestRestTools Armable()
    {
        return Worked()
            .Answer(start: SETTLED, RestCases.Output(status: 0, text: string.Empty))
            .Answer(start: ALLOWS, RestCases.Output(status: 0, text: "true\n"));
    }

    // The board listing fetched this tick, the pull request in Human Review
    private static PullRequestRestRequest Finished()
    {
        return RestCases.Request() with
        {
            Fetched = "1"u8.ToArray(),
            CachedOptionId = "OPT_HR"u8.ToArray(),
            OptionCount = "1"u8.ToArray(),
            Options = "Human Review\u001fOPT_HR\u001e"u8.ToArray(),
        };
    }

    // A board whose listing is not fetched yet this tick, with the Human Review option
    private static PullRequestRestRequest Listable()
    {
        return Finished() with { Fetched = Array.Empty<byte>(), CachedOptionId = Array.Empty<byte>() };
    }

    // No auto-merge request, the review not gated, the head a commit SHA
    private static PullRequestOpenRead Unarmed()
    {
        return RestCases.Read(
            (RestCases.AUTO_MERGE_UNSET_FIELD, "true"),
            (RestCases.REVIEW_GATED_FIELD, "true"),
            (RestCases.HEAD_SHA_FIELD, HEAD)
        );
    }
}
