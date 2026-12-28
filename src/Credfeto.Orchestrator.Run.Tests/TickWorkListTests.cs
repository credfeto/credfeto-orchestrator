using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class TickWorkListTests : TestBase
{
    [Fact]
    public void AnOkAnswerGivesTheItemsTheIgnoredEntriesAndTheGates()
    {
        TickWorkList? list = TickWorkList.Read(
            Fields(
                "ok",
                "2",
                "[1,2]",
                "1",
                "bogus",
                "5",
                "PullRequest",
                "acme/a",
                "1",
                "6",
                "Issue",
                "acme/b",
                "2",
                "ok",
                "skip-setting"
            )
        );

        Assert.NotNull(list);
        Assert.Equal(expected: "[1,2]", actual: list.ListJson);
        Assert.Equal(expected: 2, actual: list.Count);
        Assert.Equal(expected: ["bogus"], actual: list.Ignored);
        Assert.Equal(
            expected: ["5", "PullRequest", "acme/a", "1", "6", "Issue", "acme/b", "2"],
            actual: list.ItemFields
        );
        Assert.Equal(expected: ["ok", "skip-setting"], actual: list.Gates);
    }

    [Fact]
    public void AnEmptyListIsRead()
    {
        TickWorkList? list = TickWorkList.Read(Fields("ok", "0", "[]", "0"));

        Assert.NotNull(list);
        Assert.Equal(expected: 0, actual: list.Count);
    }

    [Theory]
    [InlineData("failed 0 [] 0")]
    [InlineData("ok x [] 0")]
    [InlineData("ok 0 [] 1 bogus")]
    [InlineData("ok 1 [] 0 5 Issue acme/a 1")]
    [InlineData("ok 1 [] 0 5 Issue acme/a 1 maybe")]
    [InlineData("ok 0")]
    public static void AnAnswerThatIsNotTheWorkQueuesIsNotRead(string answer)
    {
        Assert.Null(TickWorkList.Read(Fields(answer.Split(' '))));
    }

    private static IReadOnlyList<byte[]> Fields(params IReadOnlyList<string> fields)
    {
        return [.. fields.Select(static field => Encoding.UTF8.GetBytes(field))];
    }
}
