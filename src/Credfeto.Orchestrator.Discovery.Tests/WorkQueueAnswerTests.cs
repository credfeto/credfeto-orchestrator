using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discovery.Tests;

public sealed class WorkQueueAnswerTests : TestBase
{
    private const string ITEMS =
        """[{"id":1,"itemType":"Issue","repository":"o/r","priority":2},{"id":2,"itemType":"PullRequest","repository":"x/r","priority":null}]""";

    [Fact]
    public static void WithoutAnOwnerTheListIsTheFeedAndEveryItemIsRead()
    {
        string? answer = WorkQueueAnswer.Render(
            items: ITEMS,
            owner: null,
            skipRepos: "X/R",
            problem: out string problem
        );

        Assert.Equal(
            expected: "ok\02\0" + ITEMS + "\00\01\0Issue\0o/r\02\02\0PullRequest\0x/r\0null\0ok\0skip-setting\0",
            actual: answer
        );
        Assert.Equal(expected: string.Empty, actual: problem);
    }

    [Fact]
    public static void WithAnOwnerTheListIsTheOwnersItems()
    {
        string? answer = WorkQueueAnswer.Render(
            items: ITEMS,
            owner: "x",
            skipRepos: "a, b/c",
            problem: out string problem
        );

        Assert.Equal(
            expected: "ok\01\0"
                + """[{"id":2,"itemType":"PullRequest","repository":"x/r","priority":null}]"""
                + "\01\0a\02\0PullRequest\0x/r\0null\0ok\0",
            actual: answer
        );
        Assert.Equal(expected: string.Empty, actual: problem);
    }

    [Theory]
    [InlineData("[]", null)]
    [InlineData("[]", "o")]
    [InlineData(ITEMS, "nobody")]
    public static void AnEmptyListStopsAfterTheIgnoredEntryCount(string items, string? owner)
    {
        string? answer = WorkQueueAnswer.Render(items: items, owner: owner, skipRepos: "bad", problem: out string _);

        Assert.Equal(expected: "ok\00\0" + (owner is null ? items : "[]") + "\00\0", actual: answer);
    }

    [Fact]
    public static void TheTrailingNewlinesTheShellDroppedAreDropped()
    {
        string? answer = WorkQueueAnswer.Render(
            items: "[]\n\n",
            owner: null,
            skipRepos: string.Empty,
            problem: out string _
        );

        Assert.Equal(expected: "ok\00\0[]\00\0", actual: answer);
    }

    [Theory]
    [InlineData("""[{"repository":5}]""", "o", "cannot filter and count the work list: ")]
    [InlineData("5", null, "cannot read the work items: ")]
    [InlineData("2.5", "", "cannot filter and count the work list: ")]
    public static void AListMainCannotReadIsNoAnswer(string items, string? owner, string expected)
    {
        string? answer = WorkQueueAnswer.Render(
            items: items,
            owner: owner,
            skipRepos: string.Empty,
            problem: out string problem
        );

        Assert.Null(answer);
        Assert.StartsWith(
            expectedStartString: expected,
            actualString: problem,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(
        WorkQueueAnswer.UNREACHABLE,
        "https://feed.example/p?user=me",
        "unreachable\0https://feed.example/p?user=me\0"
    )]
    [InlineData(WorkQueueAnswer.UNPARSEABLE, "https://feed.example/p", "unparseable\0https://feed.example/p\0")]
    public static void AFeedThatCannotBeReadIsTheWordAndTheUrl(string status, string feed, string expected)
    {
        Assert.Equal(expected: expected, actual: WorkQueueAnswer.Failed(status: status, feed: feed));
    }
}
