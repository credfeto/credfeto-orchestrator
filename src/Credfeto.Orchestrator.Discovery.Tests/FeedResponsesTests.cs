using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discovery.Tests;

// What jq 1.8.2 prints with -r for the self-install's feed filters (lib/self-install), each answer probed with jq on
// the response; null where jq exits non-zero
public sealed class FeedResponsesTests : TestBase
{
    [Theory]
    [InlineData("newest-prerelease-version", "\"x\" {\"versions\":[\"1-main\"]}", "1-main\n")]
    [InlineData("newest-prerelease-version", "{\"versions\":[\"1.2-main\",\"01.2-main\"]}", "01.2-main\n")]
    [InlineData(
        "newest-stable-version",
        "{\"versions\":[\"11111111111111112\",\"11111111111111111\"]}",
        "11111111111111112\n"
    )]
    [InlineData("newest-stable-version", "{\"versions\":{\"a\":\"1.0\",\"b\":\"2.0\"}}", "2.0\n")]
    [InlineData("newest-stable-version", "{\"versions\":\"1.0\"}", "")]
    [InlineData("newest-prerelease-version", "null", "")]
    [InlineData("catalog-entry-url", "{\"catalogEntry\":\"a\\u0000b\"}", "ab\n")]
    [InlineData("catalog-entry-url", "{\"catalogEntry\":{\"@id\":\"a\\nb\"}}", "a\nb\n")]
    [InlineData("package-sha512", "", "")]
    public static void TheReadPrintsWhatJqPrints(string field, string response, string expected)
    {
        string? printed = FeedResponses.ResponseField(response: response, field: field, problem: out string problem);

        Assert.Equal(expected: expected, actual: printed);
        Assert.Empty(problem);
    }

    [Theory]
    [InlineData("newest-prerelease-version", "{\"versions\":[\"1-main\"]} \"x\"")]
    [InlineData("newest-prerelease-version", "{\"versions\":[\"1.0-main\\n\"]}")]
    [InlineData("newest-prerelease-version", "[]")]
    [InlineData("package-sha512", "{\"packageHashAlgorithm\":\"SHA512\",\"packageHash\":\"h\"} {")]
    public static void TheReadFailsWhereJqFails(string field, string response)
    {
        string? printed = FeedResponses.ResponseField(response: response, field: field, problem: out string problem);

        Assert.Null(printed);
        Assert.NotEmpty(problem);
    }
}
