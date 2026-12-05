using Credfeto.Orchestrator.Jq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discord.Tests;

public sealed class ItemFieldsTests : TestBase
{
    private const string ISSUE =
        "{\"title\":\"Fix it\",\"labels\":[{\"name\":\"Blocked\"}],"
        + "\"comments\":[{\"body\":\"first\"},{\"body\":\"why\\nblocked\"}],\"headRefName\":\"feat/x\"}";

    [Theory]
    [InlineData(ItemFields.Title, "Fix it\n")]
    [InlineData(ItemFields.Labels, "[{\"name\":\"Blocked\"}]\n")]
    [InlineData(ItemFields.Comments, "[{\"body\":\"first\"},{\"body\":\"why\\nblocked\"}]\n")]
    [InlineData(ItemFields.LastCommentBody, "why\nblocked\n")]
    [InlineData(ItemFields.WaitingFields, "Fix it\tfeat/x\n")]
    public static void EachFieldIsPrintedAsJqPrintsIt(string field, string expected)
    {
        Assert.Equal(expected: expected, actual: Read(json: ISSUE, field: field));
    }

    [Theory]
    [InlineData(ItemFields.Title, "")]
    [InlineData(ItemFields.Labels, "[]\n")]
    [InlineData(ItemFields.Comments, "[]\n")]
    [InlineData(ItemFields.LastCommentBody, "")]
    [InlineData(ItemFields.WaitingFields, "\t\n")]
    public static void AMissingFieldIsEmptyAsJqLeavesIt(string field, string expected)
    {
        Assert.Equal(expected: expected, actual: Read(json: "{}", field: field));
        Assert.Equal(expected: expected, actual: Read(json: "null", field: field));
    }

    [Theory]
    [InlineData(ItemFields.Title)]
    [InlineData(ItemFields.Labels)]
    [InlineData(ItemFields.WaitingFields)]
    public static void NoInputPrintsNothing(string field)
    {
        Assert.Equal(expected: string.Empty, actual: Read(json: "", field: field));
    }

    [Fact]
    public static void TheWaitingFieldsAreTsvEscaped()
    {
        Assert.Equal(
            expected: "a\\tb\\\\c\\nd\\re\t\n",
            actual: Read(json: "{\"title\":\"a\\tb\\\\c\\nd\\re\"}", field: ItemFields.WaitingFields)
        );
    }

    [Theory]
    [InlineData("{\"title\":5}", ItemFields.Title)]
    [InlineData("{\"title\":true}", ItemFields.Title)]
    [InlineData("{\"title\":[\"a\"]}", ItemFields.Title)]
    [InlineData("{\"title\":\"a\\u0000b\"}", ItemFields.Title)]
    [InlineData("[{\"title\":\"x\"}]", ItemFields.Title)]
    [InlineData("\"x\"", ItemFields.Labels)]
    [InlineData("{\"title\":\"a\"} {\"title\":\"b\"}", ItemFields.Title)]
    [InlineData("{\"comments\":{}}", ItemFields.LastCommentBody)]
    [InlineData("{\"comments\":[\"x\"]}", ItemFields.LastCommentBody)]
    [InlineData("{\"comments\":[{\"body\":7}]}", ItemFields.LastCommentBody)]
    [InlineData("{\"headRefName\":3}", ItemFields.WaitingFields)]
    [InlineData("{\"title\":\"x\"}", "bogus")]
    public static void WhatJqMightPrintDifferentlyIsRefused(string json, string field)
    {
        Assert.Throws<DiscordRefusedException>(() => Read(json: json, field: field));
    }

    private static string Read(string json, string field)
    {
        JqInput input = DiscordTextInput.Json(json);

        return ItemFields.Read(input: input, field: field);
    }
}
