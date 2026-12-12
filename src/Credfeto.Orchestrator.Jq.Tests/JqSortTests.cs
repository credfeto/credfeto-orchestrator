using System;
using System.Collections.Generic;
using System.Linq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

// glibc 2.44 qsort's merge sort, as jq's sort_by and group_by run it
public sealed class JqSortTests : TestBase
{
    [Fact]
    public static void EqualKeysKeepTheirOrder()
    {
        IReadOnlyList<string> sorted = JqSort.SortBy(
            items: ["b1", "a1", "b2", "a2", "c1", "a3"],
            key: item => item[0],
            keyCompare: (left, right) => left.CompareTo(right)
        );

        Assert.Equal(expected: ["a1", "a2", "a3", "b1", "b2", "c1"], actual: sorted);
    }

    [Fact]
    public static void GroupsAreRunsOfEqualKeysInKeyOrder()
    {
        IReadOnlyList<IReadOnlyList<string>> groups = JqSort.GroupBy(
            items: ["b1", "a1", "b2", "a2"],
            key: item => item[0],
            keyCompare: (left, right) => left.CompareTo(right)
        );

        Assert.Equal(
            expected: ["a1,a2", "b1,b2"],
            actual: groups.Select(group => string.Join(separator: ',', values: group)).ToArray()
        );
    }

    // A comparison that is not transitive (rock, paper, scissors): only msort_with_tmp's own sequence of comparisons
    // gives this order (recorded from glibc 2.44's qsort over 40-byte items, which it sorts indirectly)
    [Fact]
    public static void AComparisonThatIsNotTransitiveGivesMergeSortsOrder()
    {
        string[] items = ["rock", "paper", "scissors", "rock2"];
        List<string> compared = [];

        JqSort.Sort(items: items.AsSpan(), compare: (left, right) =>
        {
            compared.Add(left + "-" + right);

            if (Beats(winner: right, loser: left))
            {
                return -1;
            }

            return Beats(winner: left, loser: right) ? 1 : 0;
        });

        Assert.Equal(
            expected: ["rock-paper", "scissors-rock2", "rock-scissors", "rock-rock2", "paper-rock2"],
            actual: compared
        );
        Assert.Equal(expected: ["scissors", "rock", "rock2", "paper"], actual: items);
    }

    private static bool Beats(string winner, string loser)
    {
        string w = winner.TrimEnd('2');
        string l = loser.TrimEnd('2');

        return (w, l) is ("paper", "rock") or ("rock", "scissors") or ("scissors", "paper");
    }
}
