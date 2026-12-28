using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The entry's board reads (slice 127 of 128 of #252): the listing unless the shell fetched it, the card for a miss
// unless the shell cached its presence, the option named from the shell's options, the ordinal against Approved, and a
// card that could not be read as null, never as a status
public sealed class IssueBoardReadTests : TestBase
{
    [Fact]
    public void TheListingsLastEntryForTheIssueNamesItsStatus()
    {
        FakeIssuePathTools tools = new();
        tools.Listing.AddRange([("acme/r1/7", "o1"), ("acme/r1/8", "o4"), ("acme/r1/7", "o3")]);
        IssueBoardRead board = new(tools: tools, entry: IssueEntries.Request());

        Assert.Equal(expected: "Approved", actual: board.Substatus());
        Assert.True(condition: board.AtOrPastApproved() == true, userMessage: "Approved is at or past Approved");
        Assert.Equal(expected: ["item-statuses"], actual: tools.Calls);
    }

    [Fact]
    public void AListingMissReadsTheCardOnce()
    {
        FakeIssuePathTools tools = new() { Card = ("present", "o2") };
        IssueBoardRead board = new(tools: tools, entry: IssueEntries.Request());

        Assert.Equal(expected: "Planning", actual: board.Substatus());
        Assert.False(condition: board.AtOrPastApproved() == true, userMessage: "Planning is before Approved");
        Assert.Equal(expected: ["item-statuses", "item-card"], actual: tools.Calls);
    }

    [Fact]
    public void AListingTheShellFetchedIsNotReadAgain()
    {
        FakeIssuePathTools tools = new();
        IssueEntryRequest request = IssueEntries.Request() with { ListingFetched = true, CachedOptionId = "o4" };
        IssueBoardRead board = new(tools: tools, entry: request);

        Assert.Equal(expected: "Development", actual: board.Substatus());
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public void ACardWithNoKnownStatusIsUnknownAndNotApproved()
    {
        (string Presence, string OptionId)[] cards = [("absent", ""), ("present", ""), ("present", "o9")];

        foreach ((string Presence, string OptionId) card in cards)
        {
            IssueBoardRead board = new(tools: new FakeIssuePathTools { Card = card }, entry: IssueEntries.Request());

            Assert.Equal(expected: IssueBoardRead.Unknown, actual: board.Substatus());
            Assert.False(condition: board.AtOrPastApproved() == true, userMessage: "Unknown is not approved");
        }
    }

    [Fact]
    public void ACardThatCouldNotBeReadIsNoAnswer()
    {
        IssueBoardRead board = new(
            tools: new FakeIssuePathTools { Card = ("unknown", "") },
            entry: IssueEntries.Request()
        );

        Assert.Null(board.Substatus());
        Assert.Null(board.AtOrPastApproved());
    }

    [Fact]
    public void NoApprovedOptionOrNoBoardIsNotApprovedWithoutAListingRead()
    {
        FakeIssuePathTools tools = new() { Approved = true };
        IssueEntryRequest request = IssueEntries.Request();
        IssueEntryRequest noOption = request with { Options = [("Planning", "o2")] };
        IssueEntryRequest noBoard = request with { ProjectId = string.Empty };

        Assert.False(
            condition: new IssueBoardRead(tools: tools, entry: noOption).Approved() != false,
            userMessage: "no option"
        );
        Assert.False(
            condition: new IssueBoardRead(tools: tools, entry: noBoard).Approved() != false,
            userMessage: "no board"
        );
        Assert.Equal(
            expected: IssueBoardRead.Unknown,
            actual: new IssueBoardRead(tools: tools, entry: noBoard).Substatus()
        );
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public void TheApprovedListingIsAskedWithTheApprovedOptionId()
    {
        FakeIssuePathTools tools = new() { Approved = true };
        IssueBoardRead board = new(tools: tools, entry: IssueEntries.Request());

        Assert.True(condition: board.Approved() == true, userMessage: "approved");
        Assert.Equal(expected: "approved-items o3", actual: tools.Calls[0]);
        Assert.Contains(expected: "approved-items o3", collection: tools.Calls, comparer: StringComparer.Ordinal);
    }
}
