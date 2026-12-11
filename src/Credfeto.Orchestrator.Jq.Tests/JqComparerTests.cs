using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

public sealed class JqComparerTests : TestBase
{
    [Fact]
    public static void KindsSortInJqOrder()
    {
        JqValue[] values =
        [
            JqValue.FromObject([]),
            JqValue.FromArray([]),
            JqValue.FromString("a"),
            JqValue.FromNumberLiteral("1"),
            JqValue.True,
            JqValue.False,
            JqValue.Null,
        ];

        IReadOnlyList<JqValue> sorted = JqOps.Sort(values);

        Assert.Equal(
            expected:
            [
                JqKind.NULL,
                JqKind.FALSE,
                JqKind.TRUE,
                JqKind.NUMBER,
                JqKind.TEXT,
                JqKind.ARRAY,
                JqKind.DICTIONARY,
            ],
            actual: sorted.Select(static value => value.Kind)
        );
    }

    [Fact]
    public static void StringsSortByCodePointNotUtf16()
    {
        // U+FF5E sorts before U+1F600 by code point, but after it by UTF-16 code unit
        IReadOnlyList<JqValue> sorted = JqOps.Sort([
            JqValue.FromString("\U0001F600"),
            JqValue.FromString("\uFF5E"),
            JqValue.FromString("A"),
        ]);

        Assert.Equal(
            expected: ["A", "\uFF5E", "\U0001F600"],
            actual: sorted.Select(static value => value.Text),
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public static void NumbersSortNumerically()
    {
        IReadOnlyList<JqValue> sorted = JqOps.Sort([
            JqValue.FromNumberLiteral("10"),
            JqValue.FromNumberLiteral("2"),
            JqValue.FromNumberLiteral("1.0"),
        ]);

        Assert.Equal(
            expected: ["1.0", "2", "10"],
            actual: sorted.Select(static value => value.Text),
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public static void ArraysSortElementByElementThenByLength()
    {
        JqValue shortArray = JqValue.FromArray([JqValue.FromNumberLiteral("1")]);
        JqValue longArray = JqValue.FromArray([JqValue.FromNumberLiteral("1"), JqValue.FromNumberLiteral("0")]);
        JqValue larger = JqValue.FromArray([JqValue.FromNumberLiteral("2")]);

        IReadOnlyList<JqValue> sorted = JqOps.Sort([larger, longArray, shortArray]);

        Assert.Equal(expected: [shortArray, longArray, larger], actual: sorted);
    }

    [Fact]
    public static void ObjectsSortByTheirKeysThenTheirValues()
    {
        JqValue a2 = Object("a", "2");
        JqValue a1 = Object("a", "1");
        JqValue b0 = Object("b", "0");

        IReadOnlyList<JqValue> sorted = JqOps.Sort([b0, a2, a1]);

        Assert.Equal(expected: [a1, a2, b0], actual: sorted);
        Assert.Equal(expected: 0, actual: JqComparer.Instance.Compare(x: Object("a", "1"), y: a1));
    }

    [Fact]
    public static void NullReferencesSortFirst()
    {
        Assert.Equal(expected: 0, actual: JqComparer.Instance.Compare(x: null, y: null));
        Assert.True(
            JqComparer.Instance.Compare(x: null, y: JqValue.Null) < 0,
            userMessage: "A null reference sorts before any value"
        );
        Assert.True(
            JqComparer.Instance.Compare(x: JqValue.Null, y: null) > 0,
            userMessage: "Any value sorts after a null reference"
        );
        Assert.Equal(expected: 0, actual: JqStringComparer.Instance.Compare(x: null, y: string.Empty));
        Assert.Equal(expected: 0, actual: JqComparer.Instance.Compare(x: JqValue.True, y: JqValue.FromBoolean(true)));
    }

    [Theory]
    [InlineData("10000000000000001", "10000000000000000", 1)]
    [InlineData("1.0", "1", 0)]
    [InlineData("100e-2", "1", 0)]
    [InlineData("-0", "0", 0)]
    [InlineData("0E+999999999", "0", 0)]
    [InlineData("1e1000", "1e1001", -1)]
    [InlineData("-1e1000", "-1e1001", 1)]
    [InlineData("0.30000000000000001", "0.3", 1)]
    [InlineData("-10000000000000001", "-10000000000000000", -1)]
    public static void LiteralsCompareExactlyAsJqComparesThem(string left, string right, int expected)
    {
        int compared = JqComparer.Instance.Compare(
            x: JqStreamReader.Read(left).Values[0],
            y: JqStreamReader.Read(right).Values[0]
        );

        Assert.Equal(expected: expected, actual: Math.Sign(compared));
    }

    [Fact]
    public static void NanSortsBelowEveryNumberAndEqualsNothing()
    {
        JqValue nan = JqStreamReader.Read("nan").Values[0];
        JqValue lowest = JqStreamReader.Read("-infinity").Values[0];

        Assert.Equal(expected: JqKind.NUMBER, actual: nan.Kind);
        Assert.True(nan.IsTruthy, userMessage: "nan is a number, so true");
        Assert.Equal(expected: "null", actual: JqFormatter.ToJson(nan));
        Assert.Equal(expected: -1, actual: JqComparer.Instance.Compare(x: nan, y: lowest));
        Assert.Equal(expected: 1, actual: JqComparer.Instance.Compare(x: lowest, y: nan));
        Assert.Equal(expected: -1, actual: JqComparer.Instance.Compare(x: nan, y: nan));
        Assert.False(JqBuiltins.Equal(left: nan, right: JqValue.Null), userMessage: "nan is not null");
    }

    private static JqValue Object(string key, string number)
    {
        return JqValue.FromObject([new(Name: key, Value: JqValue.FromNumberLiteral(number))]);
    }
}
