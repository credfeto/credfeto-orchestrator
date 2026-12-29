using System;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// An open Issue's Blocked checks on the entry (slice 127 of 128 of #252): the Blocked re-plan only for a Blocked Issue
// with no plan, every answer definite and its card at Not Started or Planning; any other Blocked Issue skipped as
// blocked; the capped reset of an un-Blocked Issue, and a marker that cannot be read or removed skipping it
public sealed class IssueEntryBlockedTests : TestBase
{
    [Fact]
    public async Task ABlockedIssueWithNoPlanAndItsCardInPlanningIsReplannedAsync()
    {
        FakeIssuePathTools tools = Blocked(IssuePaths.NO_PLAN);
        tools.Card = ("present", "o2");

        IssueEntryDecision decision = await IssuePaths
            .Path(tools)
            .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

        Assert.True(condition: decision.Replanning, userMessage: "the re-plan notice is sent");
        Assert.Equal(expected: IssuePath.Work, actual: decision.Path.Verdict);
        Assert.Contains(expected: "mark blocked-replan", collection: tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Contains(
            expected: "info: Issue #7 in acme/r1 is blocked with no plan posted, re-invoking to plan",
            collection: tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(expected: "clear blocked", collection: tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task ABlockedIssueWithAPlanIsNeverReplannedOrWorkedAsync()
    {
        FakeIssuePathTools tools = Blocked(IssuePaths.WITH_PLAN);
        tools.Card = ("present", "o2");

        IssueEntryDecision decision = await IssuePaths
            .Path(tools)
            .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

        AssertBlocked(decision: decision, tools: tools);
    }

    // Each answer the re-plan turns on, unknown or against it: the Issue stays Blocked and skipped, never worked
    [Fact]
    public async Task NoUnknownOrUnfitAnswerReplansABlockedIssueAsync()
    {
        Action<FakeIssuePathTools>[] answers =
        [
            tools => tools.Markers["blocked-replan"] = null,
            tools => tools.Markers["blocked-replan"] = true,
            tools => tools.Markers["runaway-blocked"] = null,
            tools => tools.Markers["runaway-blocked"] = true,
            tools => tools.Counts = null,
            tools => tools.Counts = (10, 0),
            tools => tools.Counts = (0, 3),
            tools => tools.Card = ("unknown", ""),
            tools => tools.Card = ("absent", ""),
            tools => tools.Card = ("present", "o3"),
            tools => tools.Card = ("present", "o9"),
            tools => tools.Json = "{",
        ];

        foreach (Action<FakeIssuePathTools> answer in answers)
        {
            FakeIssuePathTools tools = Blocked(IssuePaths.NO_PLAN);
            tools.Card = ("present", "o1");
            answer(tools);

            IssueEntryDecision decision = await IssuePaths
                .Path(tools)
                .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

            AssertBlocked(decision: decision, tools: tools);
        }
    }

    [Fact]
    public async Task AReplanMarkerThatCannotBeWrittenSkipsTheIssueAsync()
    {
        FakeIssuePathTools tools = Blocked(IssuePaths.NO_PLAN);
        tools.Card = ("present", "o1");
        tools.Marks = false;

        IssueEntryDecision decision = await IssuePaths
            .Path(tools)
            .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Path.Counter);
        Assert.Equal(
            expected: "blocked with no plan, but the blocked-replan marker could not be written - skipping this item for now",
            actual: decision.Path.Status
        );
        Assert.False(condition: decision.Replanning, userMessage: "no re-plan notice");
    }

    [Fact]
    public async Task ABlockedSkipMarksAnIssueAtACapForForgivenessAsync()
    {
        FakeIssuePathTools tools = Blocked(IssuePaths.WITH_PLAN);
        tools.Counts = (10, 0);

        _ = await IssuePaths
            .Path(tools)
            .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "mark runaway-blocked", actual: tools.Calls[^1]);
        Assert.Equal(expected: ["info: Issue #7 in acme/r1 is blocked - skipping"], actual: tools.Lines);
    }

    [Fact]
    public async Task AnUnblockedIssueAtACapHasItsBudgetResetOnceBlockedIsGoneLiveAsync()
    {
        FakeIssuePathTools tools = new();
        tools.Markers["runaway-blocked"] = true;

        IssueEntryDecision decision = await IssuePaths
            .Path(tools)
            .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: IssuePath.Work, actual: decision.Path.Verdict);
        Assert.Equal(
            expected: ["marker runaway-blocked", "Blocked gone live?", "clear runaway-blocked", "save-invocations 0 0"],
            actual: tools.Calls[2..6]
        );
    }

    [Fact]
    public async Task AnUnblockedIssueStillBlockedLiveIsSkippedAsBlockedAsync()
    {
        FakeIssuePathTools tools = new() { GoneLive = false };
        tools.Markers["runaway-blocked"] = true;

        IssueEntryDecision decision = await IssuePaths
            .Path(tools)
            .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

        AssertBlocked(decision: decision, tools: tools);
    }

    [Fact]
    public async Task ARunawayMarkerThatCannotBeReadOrRemovedSkipsTheIssueAsync()
    {
        FakeIssuePathTools unread = new();
        unread.Markers["runaway-blocked"] = null;
        FakeIssuePathTools kept = new();
        kept.Markers["runaway-blocked"] = true;
        _ = kept.KeptMarkers.Add("runaway-blocked");

        foreach (FakeIssuePathTools tools in new[] { unread, kept })
        {
            IssueEntryDecision decision = await IssuePaths
                .Path(tools)
                .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

            Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Path.Counter);
            Assert.Equal(
                expected: "could not read or remove the runaway-blocked marker - skipping this item for now",
                actual: decision.Path.Status
            );
            Assert.Equal(
                expected: "warn: Skipping Issue #7 in acme/r1: could not read or remove its runaway-blocked marker - retrying next tick",
                actual: tools.Lines[^1]
            );
        }
    }

    [Fact]
    public async Task ResetCountersThatCannotBeWrittenDieAsBashDidAsync()
    {
        FakeIssuePathTools tools = new() { Saves = false };
        tools.Markers["runaway-blocked"] = true;

        IssueEntryDecision decision = await IssuePaths
            .Path(tools)
            .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: IssuePath.Died, actual: decision.Path.Verdict);
        Assert.Equal(
            expected: "Failed to write invocation guard file: /s/Issue_7.invocations",
            actual: decision.Path.Message
        );
    }

    private static FakeIssuePathTools Blocked(string json)
    {
        return new() { Json = json, Fields = new(State: "OPEN", Title: "T", Blocked: true) };
    }

    private static void AssertBlocked(IssueEntryDecision decision, FakeIssuePathTools tools)
    {
        Assert.Equal(expected: IssuePath.Skip, actual: decision.Path.Verdict);
        Assert.Equal(expected: IssuePath.BlockedCounter, actual: decision.Path.Counter);
        Assert.Equal(expected: "blocked - skipping", actual: decision.Path.Status);
        Assert.True(condition: decision.BlockedNotice, userMessage: "the blocked notice is sent");
        Assert.False(condition: decision.Replanning, userMessage: "no re-plan");
        Assert.DoesNotContain(
            expected: "mark blocked-replan",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }
}
