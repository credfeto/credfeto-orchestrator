using System.Linq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discovery.Tests;

// What jq 1.8.2 prints for lib/project-status's reads of the Workflow board, each answer probed with jq on the input;
// null where jq exits non-zero
public sealed class ProjectStatusFieldsTests : TestBase
{
    private static readonly string[] States =
    [
        "Not Started",
        "Planning",
        "Approved",
        "Development",
        "AI Simplify",
        "AI Review",
        "AI Security Review",
        "AI Coverage",
        "Human Review",
        "Complete",
    ];

    private static readonly string AllStates =
        "{\"options\":["
        + string.Join(separator: ',', values: States.Select(static state => "{\"name\":\"" + state + "\"}"))
        + "]}";

    [Theory]
    [InlineData("converted", "{\"status\":{\"options\":[]},\"workflows\":\"x\"}", "false\n")]
    [InlineData("id", "{\"id\":{\"a\":[1]}}", "{\n  \"a\": [\n    1\n  ]\n}\n")]
    [InlineData("id", "{\"id\":1.50}", "1.50\n")]
    [InlineData("id", "{\"id\":\"a\"} {\"id\":\"b\"}", "a\nb\n")]
    [InlineData("id", "\"x\" {\"id\":\"b\"}", "b\n")]
    [InlineData("status-node", "{\"status\":\"x\"}", "\"x\"\n")]
    [InlineData("status", "{\"status\":nan}", "null\n")]
    [InlineData("legacy-id", "{\"legacy\":{\"id\":\"a\\u0001b\"}}", "a\u0001b\n")]
    [InlineData(
        "board-shape",
        "{\"fields\":{\"nodes\":{\"a\":{\"name\":\"Status\",\"id\":1}}}}",
        "{\"status\":{\"name\":\"Status\",\"id\":1},\"legacy\":null,\"workflows\":[]}\n"
    )]
    [InlineData("has-all-states", "{\"options\":{\"a\":{\"name\":\"Planning\"}}}", "false\n")]
    [InlineData(
        "removed-workflow-id",
        "{\"workflows\":[{\"name\":\"Pull request linked to issue\",\"enabled\":true,\"id\":false},"
            + "{\"name\":\"Pull request linked to issue\",\"enabled\":true,\"id\":\"w2\"}]}",
        ""
    )]
    public static void TheReadPrintsWhatJqPrints(string field, string json, string expected)
    {
        string? printed = ProjectStatusFields.Field(json: json, field: field, problem: out string problem);

        Assert.Equal(expected: expected, actual: printed);
        Assert.Empty(problem);
    }

    [Fact]
    public static void ConvertedReadsALaterPartOnlyWhenTheEarlierOnesAreTrue()
    {
        Assert.Equal(
            expected: "true\n",
            actual: ProjectStatusFields.Field(
                json: "{\"status\":" + AllStates + "}",
                field: "converted",
                problem: out _
            )
        );

        // nan is a number, so not null
        Assert.Equal(
            expected: "false\n",
            actual: ProjectStatusFields.Field(
                json: "{\"status\":" + AllStates + ",\"legacy\":nan}",
                field: "converted",
                problem: out _
            )
        );

        // every state is there and there is no legacy field, so jq reads the workflows, and cannot iterate a string
        Assert.Null(
            ProjectStatusFields.Field(
                json: "{\"status\":" + AllStates + ",\"workflows\":\"x\"}",
                field: "converted",
                problem: out _
            )
        );
    }

    [Theory]
    [InlineData("board-shape", "\"x\"")]
    [InlineData("id", "{\"id\":\"a\"} \"x\"")]
    [InlineData("status", "{\"status\":1} {")]
    public static void TheReadFailsWhereJqFails(string field, string json)
    {
        string? printed = ProjectStatusFields.Field(json: json, field: field, problem: out string problem);

        Assert.Null(printed);
        Assert.NotEmpty(problem);
    }
}
