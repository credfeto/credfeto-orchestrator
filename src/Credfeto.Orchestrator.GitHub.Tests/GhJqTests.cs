using System.Text;
using Credfeto.Orchestrator.GitHub.Api;
using Credfeto.Orchestrator.Jq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// The --jq programs oneshot gave gh, run as gh ran them
public sealed class GhJqTests : TestBase
{
    [Theory]
    [InlineData(".a.b", true)]
    [InlineData(".autoMergeAllowed", true)]
    [InlineData("[.labels[].name] | index(\"Blocked\") != null", true)]
    [InlineData(".labels | length", false)]
    [InlineData(".a[0]", false)]
    public static void OnlyTheProgramsOneshotGaveAreKnown(string program, bool known)
    {
        Assert.Equal(expected: known, actual: GhJq.IsKnown(program));
    }

    [Theory]
    [InlineData("{\"a\":{\"b\":\"text\"}}", ".a.b", "text\n")]
    [InlineData("{\"a\":{\"b\":null}}", ".a.b", "\n")]
    [InlineData("{\"a\":{}}", ".a.b", "\n")]
    [InlineData("{\"a\":{\"b\":[1,{\"c\":true}]}}", ".a.b", "[1,{\"c\":true}]\n")]
    [InlineData("{\"a\":7}", ".a", "7\n")]
    public static void AFieldPathPrintsAsGhPrintedIt(string json, string program, string expected)
    {
        Assert.Equal(expected: expected, actual: Run(json: json, program: program));
    }

    [Fact]
    public static void AFieldPathIntoAScalarFails()
    {
        Assert.Null(GhJq.Run(program: ".a.b", input: JqParser.Parse("{\"a\":\"x\"}")));
    }

    [Theory]
    [InlineData("{\"labels\":[{\"name\":\"AI-Work\"},{\"name\":\"Blocked\"}]}", "true\n")]
    [InlineData("{\"labels\":[{\"name\":\"blocked\"}]}", "false\n")]
    [InlineData("{\"labels\":[]}", "false\n")]
    public static void TheLabelIndexSaysWhetherTheNameIsThere(string json, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: Run(json: json, program: "[.labels[].name] | index(\"Blocked\") != null")
        );
    }

    private static string? Run(string json, string program)
    {
        byte[]? printed = GhJq.Run(program: program, input: JqParser.Parse(json));

        return printed is null ? null : Encoding.UTF8.GetString(printed);
    }
}
