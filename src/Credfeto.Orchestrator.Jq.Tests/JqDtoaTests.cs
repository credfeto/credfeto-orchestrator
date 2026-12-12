using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

// How jq 1.8.2 prints a double (an arithmetic result), probed with jq -c
public sealed class JqDtoaTests : TestBase
{
    [Theory]
    [InlineData(0.0, "0")]
    [InlineData(-0.0, "-0")]
    [InlineData(5.0, "5")]
    [InlineData(2.75, "2.75")]
    [InlineData(0.30000000000000004, "0.30000000000000004")]
    [InlineData(1e15, "1000000000000000")]
    [InlineData(1e16, "1e+16")]
    [InlineData(1.23e17, "123000000000000000")]
    [InlineData(1.2345678901234568e17, "123456789012345680")]
    [InlineData(9.007199254740994e22, "90071992547409940000000")]
    [InlineData(1e21, "1e+21")]
    [InlineData(3e16, "3e+16")]
    [InlineData(1e100, "1e+100")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.001, "0.001")]
    [InlineData(1e-5, "1e-05")]
    [InlineData(100.00001, "100.00001")]
    [InlineData(101.80001025, "101.80001025")]
    [InlineData(5e-324, "5e-324")]
    [InlineData(double.MaxValue, "1.7976931348623157e+308")]
    [InlineData(double.MinValue, "-1.7976931348623157e+308")]
    public static void ADoublePrintsAsDtoaFormatsIt(double value, string expected)
    {
        Assert.Equal(expected: expected, actual: JqDtoa.Format(value));
    }
}
