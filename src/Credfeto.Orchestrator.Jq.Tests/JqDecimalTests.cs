using System.Globalization;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

// Expectations printed by jq 1.8.2: tonumber's literals, their doubles, unary minus and jv_cmp's number order
public sealed class JqDecimalTests : TestBase
{
    // tostring of tonumber: decNumber's text for a literal, null for nan, the largest double for an infinity
    [Theory]
    [InlineData("5", "5")]
    [InlineData("+5", "5")]
    [InlineData("007", "7")]
    [InlineData("1e2", "1E+2")]
    [InlineData("1.50", "1.50")]
    [InlineData(".5", "0.5")]
    [InlineData("5.", "5")]
    [InlineData("-0", "-0")]
    [InlineData("0e5", "0E+5")]
    [InlineData("0.0000001", "1E-7")]
    [InlineData("nan", "null")]
    [InlineData("-sNaN00", "null")]
    [InlineData("Infinity", "1.7976931348623157e+308")]
    [InlineData("-inf", "-1.7976931348623157e+308")]
    [InlineData("1e1000000000", "1.7976931348623157e+308")]
    [InlineData("0e1000000000", "0E+999999999")]
    [InlineData("15e-1147483647", "2E-1147483646")]
    public static void TonumberReadsTheLiteral(string text, string expected)
    {
        JqDecimal? number = JqDecimal.FromText(text);

        Assert.NotNull(number);
        Assert.Equal(expected: expected, actual: number.ToJson());
    }

    // Where tonumber raises an error
    [Theory]
    [InlineData("")]
    [InlineData(" 5")]
    [InlineData("5 ")]
    [InlineData("0x10")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData(".")]
    [InlineData("-")]
    [InlineData("--5")]
    [InlineData("1.2.3")]
    [InlineData("nan1")]
    [InlineData("infinit")]
    [InlineData("5\0")]
    [InlineData("\u0131nf")]
    public static void TonumberFails(string text)
    {
        Assert.Null(JqDecimal.FromText(text));
    }

    // jvp_literal_number_to_double: the decimal rounded half even to 17 digits, then read as a double
    [Theory]
    [InlineData("9007199254740993", 9007199254740992.0)]
    [InlineData("9007199254740993.4999", 9007199254740994.0)]
    [InlineData("9007199254740994.99999", 9007199254740996.0)]
    [InlineData("12345678901234565", 12345678901234564.0)]
    [InlineData("12345678901234575", 12345678901234576.0)]
    [InlineData("1E+384", double.PositiveInfinity)]
    [InlineData("1e-400", 0.0)]
    public static void ALiteralsDoubleIsRoundedToSeventeenDigitsFirst(string text, double expected)
    {
        Assert.Equal(expected: expected, actual: JqDecimal.FromText(text)!.Value);
    }

    // Two literals compare exactly; a literal and a double by their doubles; nan below everything, itself included
    [Theory]
    [InlineData("10000000000000001", "10000000000000000", 1)]
    [InlineData("1.50", "1.5", 0)]
    [InlineData("-0", "0e5", 0)]
    [InlineData("inf", "1e400", 1)]
    [InlineData("-inf", "-1e999999999", -1)]
    [InlineData("nan", "nan", -1)]
    [InlineData("nan", "-inf", -1)]
    [InlineData("-inf", "nan", 1)]
    public static void LiteralsCompareExactly(string left, string right, int expected)
    {
        Assert.Equal(
            expected: expected,
            actual: JqDecimal.Compare(left: JqDecimal.FromText(left)!, right: JqDecimal.FromText(right)!)
        );
    }

    [Theory]
    [InlineData("10000000000000001", 1e16, 0)]
    [InlineData("1e400", double.PositiveInfinity, 0)]
    [InlineData("0.1", 0.1, 0)]
    [InlineData("-0", 0.0, 0)]
    public static void ALiteralComparesWithADoubleAsADouble(string literal, double value, int expected)
    {
        Assert.Equal(
            expected: expected,
            actual: JqDecimal.Compare(left: JqDecimal.FromText(literal)!, right: JqDecimal.FromDouble(value))
        );
    }

    // jv_number_negate keeps a literal's digits (so its exact order), and decNumberMinus makes zero positive
    [Theory]
    [InlineData("10000000000000001", "10000000000000000", -1)]
    [InlineData("-0", "0", 0)]
    [InlineData("inf", "1e400", -1)]
    public static void NegatingKeepsALiteral(string left, string right, int expected)
    {
        Assert.Equal(
            expected: expected,
            actual: JqDecimal.Compare(
                left: JqDecimal.FromText(left)!.Negate(),
                right: JqDecimal.FromText(right)!.Negate()
            )
        );
    }

    // + gives a double whatever it adds
    [Theory]
    [InlineData("0.1", "0.2", "0.30000000000000004")]
    [InlineData("1e2", "0", "100")]
    [InlineData("inf", "-inf", "null")]
    [InlineData("-0", "-0", "-0")]
    public static void AddingGivesADouble(string left, string right, string expected)
    {
        JqDecimal sum = JqDecimal.Add(left: JqDecimal.FromText(left)!, right: JqDecimal.FromText(right)!);

        Assert.Equal(expected: expected, actual: sum.ToJson());
    }

    [Fact]
    public static void ZeroIsALiteral()
    {
        Assert.Equal(expected: "0", actual: JqDecimal.Zero.ToJson());
        Assert.Equal(expected: "0", actual: JqDecimal.Zero.Value.ToString(provider: CultureInfo.InvariantCulture));
    }
}
