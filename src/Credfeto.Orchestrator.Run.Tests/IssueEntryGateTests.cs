using System;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The board's two answers on the entry (slice 127 of 128 of #252) and the plan gate behind them: a board read that
// cannot be told skips the Issue (never guessed as approved or as not approved), and nothing the entry reads lets an
// Issue with a plan posted and no approval on the board be worked while unchanged
public sealed class IssueEntryGateTests : TestBase
{
    [Fact]
    public void AnApprovedListingThatCannotBeReadSkipsTheIssue()
    {
        FakeIssuePathTools tools = new() { Approved = null };

        IssueEntryDecision decision = IssuePaths.Path(tools).Enter(IssueEntries.Request());

        AssertBoardUnread(decision: decision, tools: tools);
        Assert.Equal(expected: "approved-items o3", actual: tools.Calls[^1]);
    }

    [Fact]
    public void ACardThatCannotBeReadSkipsTheIssue()
    {
        FakeIssuePathTools tools = new() { Card = ("unknown", "") };

        IssueEntryDecision decision = IssuePaths.Path(tools).Enter(IssueEntries.Request());

        AssertBoardUnread(decision: decision, tools: tools);
    }

    [Fact]
    public void ACardTheShellCouldNotReadSkipsTheIssue()
    {
        FakeIssuePathTools tools = new();
        IssueEntryRequest request = IssueEntries.Request() with { ListingFetched = true, CachedPresence = "unknown" };

        IssueEntryDecision decision = IssuePaths.Path(tools).Enter(request);

        AssertBoardUnread(decision: decision, tools: tools);
        Assert.DoesNotContain(expected: "item-card", collection: tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void ARepositoryWithNoBoardReadsNoBoardAndIsNotApproved()
    {
        FakeIssuePathTools tools = new();
        IssueEntryRequest request = IssueEntries.Request() with { ProjectId = string.Empty };

        IssueEntryDecision decision = IssuePaths.Path(tools).Enter(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Path.Verdict);
        Assert.Equal(expected: "false", actual: decision.PlanApprovedOrLater);
        Assert.DoesNotContain(expected: "item-statuses", collection: tools.Calls, comparer: StringComparer.Ordinal);
        Assert.DoesNotContain(expected: "approved-items o3", collection: tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void ACardPastApprovedInTheListingIsAtOrPastApproved()
    {
        FakeIssuePathTools tools = new();
        tools.Listing.Add(("acme/r1/7", "o4"));

        IssueEntryDecision decision = IssuePaths.Path(tools).Enter(IssueEntries.Request());

        Assert.Equal(expected: "true", actual: decision.PlanApprovedOrLater);
        Assert.Equal(expected: "clear plan-block", actual: tools.Calls[^3]);
        Assert.DoesNotContain(expected: "item-card", collection: tools.Calls, comparer: StringComparer.Ordinal);
    }

    // The plan gate behind the entry: an unchanged Issue with a plan posted whose card is not at or past Approved is
    // never worked, whatever its Blocked checks, budget, markers and board reads answered
    [Fact]
    public void NoEntryAnswerLetsAnUnapprovedUnchangedIssueWithAPlanBeWorked()
    {
        bool[] blockedLabels = [false, true];
        bool?[] markers = [false, true, null];
        (string Presence, string OptionId)[] cards =
        [
            ("absent", ""),
            ("present", "o1"),
            ("present", "o2"),
            ("unknown", ""),
        ];
        bool?[] approved = [false, null];

        foreach (bool blocked in blockedLabels)
        {
            foreach (bool? marker in markers)
            {
                foreach ((string Presence, string OptionId) card in cards)
                {
                    foreach (bool? exactly in approved)
                    {
                        AssertNotWorked(blocked: blocked, marker: marker, card: card, approved: exactly);
                    }
                }
            }
        }
    }

    // A board answer that cannot be read never lets the Issue through, whatever fingerprint was saved
    [Fact]
    public void AnUnreadBoardNeverLetsAnIssueBeWorked()
    {
        string[] saved = [string.Empty, IssueEntries.Fingerprint(json: IssuePaths.NO_PLAN, approved: true)];

        foreach (string fingerprint in saved)
        {
            FakeIssuePathTools listing = new() { Approved = null, Saved = fingerprint };
            FakeIssuePathTools card = new() { Card = ("unknown", ""), Saved = fingerprint };

            foreach (FakeIssuePathTools tools in new[] { listing, card })
            {
                IssueEntryDecision decision = IssuePaths.Path(tools).Enter(IssueEntries.Request());

                AssertBoardUnread(decision: decision, tools: tools);
            }
        }
    }

    [Fact]
    public void TheAnswerIsTheIssuePathsFieldsThenTheEntrysEachNulEnded()
    {
        IssuePathDecision path = IssuePathDecision.Notified(counter: "unchanged", status: "s", notice: "why");
        IssueEntryDecision decision = IssueEntryDecision.Early(path) with
        {
            State = "OPEN",
            Title = "T",
            TrustedLogins = "[]",
            PlanApprovedOrLater = "false",
            Replanning = true,
            BoardReached = true,
        };

        Assert.Equal(
            expected: "issue\0skip\0\00\0unchanged\0s\0why\0\0OPEN\0T\0[]\0\0false\01\00\01\0",
            actual: Encoding.UTF8.GetString(IssuePath.Answer(decision))
        );
    }

    private static void AssertNotWorked(
        bool blocked,
        bool? marker,
        (string Presence, string OptionId) card,
        bool? approved
    )
    {
        FakeIssuePathTools tools = new()
        {
            Json = IssuePaths.WITH_PLAN,
            Fields = new(State: "OPEN", Title: "T", Blocked: blocked),
            Card = card,
            Approved = approved,
            Saved = IssueEntries.Fingerprint(json: IssuePaths.WITH_PLAN, approved: false),
            PlanBlock = marker,
        };
        tools.Markers["runaway-blocked"] = marker;
        tools.Markers["blocked-replan"] = marker;

        IssueEntryDecision decision = IssuePaths.Path(tools).Enter(IssueEntries.Request());

        Assert.False(
            condition: StringComparer.Ordinal.Equals(x: decision.Path.Verdict, y: IssuePath.Work),
            userMessage: "an unapproved unchanged Issue with a plan is never worked"
        );
        Assert.False(condition: decision.Replanning, userMessage: "an Issue with a plan is never re-planned");
    }

    private static void AssertBoardUnread(IssueEntryDecision decision, FakeIssuePathTools tools)
    {
        Assert.Equal(expected: IssuePath.Skip, actual: decision.Path.Verdict);
        Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Path.Counter);
        Assert.Equal(
            expected: "could not read the Workflow board status - skipping this item for now",
            actual: decision.Path.Status
        );
        Assert.Equal(
            expected: "warn: Skipping Issue #7 in acme/r1: could not read its Workflow board status - retrying next tick",
            actual: tools.Lines[^1]
        );
        Assert.DoesNotContain(expected: "saved-fingerprint", collection: tools.Calls, comparer: StringComparer.Ordinal);
    }
}
