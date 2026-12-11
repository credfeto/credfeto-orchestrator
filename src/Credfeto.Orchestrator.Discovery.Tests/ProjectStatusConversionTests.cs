using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discovery.Tests;

// What jq 1.8.2 prints for the Workflow board conversion's jq in lib/project-status, each answer probed with jq on
// the input; null where jq exits non-zero, or where a request's values cannot have arrived intact
public sealed class ProjectStatusConversionTests : TestBase
{
    private const string DELETE_FIELD_QUERY =
        "mutation($f:ID!){deleteProjectV2Field(input:{fieldId:$f}){projectV2Field{... on ProjectV2SingleSelectField"
        + "{id}}}}";

    [Theory]
    [InlineData("has-errors", "{\"errors\":-0}", "false\n")]
    [InlineData("has-errors", "{\"errors\":0.5}", "true\n")]
    [InlineData("has-errors", "{\"errors\":nan}", "false\n")]
    [InlineData("error-messages", "{\"errors\":[{\"message\":\"a\"},\"x\"]} {\"errors\":[]}", "a\n")]
    [InlineData(
        "item-rows",
        "{\"nodes\":[{\"id\":1},\"x\"]} {\"nodes\":[]}",
        "{\"id\":1,\"closed\":false,\"legacy\":null,\"status\":null}\n"
    )]
    [InlineData(
        "extra-option-names",
        "[{\"name\":[\"Planning\",\"Approved\"]},{\"name\":5},{\"name\":null},{\"name\":\"X\"}]",
        "5, , X\n"
    )]
    [InlineData(
        "item-writes",
        "{\"options\":[{\"id\":\"o\",\"name\":\"Complete\"}]} 5\n{\"id\":\"i\",\"closed\":true}\n",
        "i\u001fo\u001fComplete\n"
    )]
    [InlineData("item-writes", "{\"options\":\"x\"}\n{\"id\":\"i\",\"closed\":false,\"legacy\":null}\n", "")]
    [InlineData(
        "mismatches",
        "{\"id\":\"i\",\"legacy\":10000000000000001,\"status\":10000000000000000}\n",
        "[\"i\"]\n"
    )]
    [InlineData("mismatches", "{\"id\":\"i\",\"legacy\":1.0,\"status\":1}\n", "[]\n")]
    [InlineData(
        "delete-field-request",
        "a\u0001b",
        "{\"query\":\"" + DELETE_FIELD_QUERY + "\",\"variables\":{\"f\":\"a\\u0001b\"}}\n"
    )]
    public static void TheReadPrintsWhatJqPrints(string field, string input, string expected)
    {
        string? printed = ProjectStatusConversion.Field(input: input, field: field, problem: out string problem);

        Assert.Equal(expected: expected, actual: printed);
        Assert.Empty(problem);
    }

    [Fact]
    public static void TheOptionsArgumentIsReadAsArgjsonReadsIt()
    {
        string? printed = ProjectStatusConversion.Field(
            input: "f\u001f\uFEFF[1.0]",
            field: "update-field-request",
            problem: out _
        );

        Assert.EndsWith(
            expectedEndString: "\"variables\":{\"f\":\"f\",\"o\":[1.0]}}\n",
            actualString: printed,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("has-errors", "{\"errors\":true}")]
    [InlineData("error-messages", "{\"errors\":[{\"message\":\"a\"},\"x\"]}")]
    [InlineData("item-writes", "{\"options\":[]} {\"options\":[]}\n{\"id\":\"i\",\"closed\":true}\n")]
    [InlineData("item-writes", "{\"options\":\"x\"}\n{\"id\":\"i\",\"closed\":true}\n")]
    [InlineData("update-field-request", "f\u001f[] []")]
    [InlineData("delete-field-request", "a\u001fb")]
    public static void TheReadFailsWhereJqFailsOrTheValuesCannotArriveIntact(string field, string input)
    {
        string? printed = ProjectStatusConversion.Field(input: input, field: field, problem: out string problem);

        Assert.Null(printed);
        Assert.NotEmpty(problem);
    }
}
