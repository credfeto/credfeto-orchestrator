using System.Collections.Generic;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

// jq 1.8.2 -r '.a' over each stream, probed: what it prints and whether it exits 0
public sealed class JqRunTests : TestBase
{
    [Theory]
    [InlineData("", "", true)]
    [InlineData(" \n", "", true)]
    [InlineData("{\"a\":1}", "1\n", true)]
    [InlineData("{\"a\":1} {\"a\":\"x\"}", "1\nx\n", true)]
    [InlineData("[] {\"a\":2}", "2\n", true)]
    [InlineData("{\"a\":2} []", "2\n", false)]
    [InlineData("{\"a\":2} [] null", "2\nnull\n", true)]
    [InlineData("{\"a\":2} x", "2\n", false)]
    [InlineData("{\"a\":2} 1,", "2\n", false)]
    [InlineData("{\"a\":[1,{\"b\":{}}]}", "[\n  1,\n  {\n    \"b\": {}\n  }\n]\n", true)]
    public static void RunsTheProgramOnceAText(string input, string output, bool succeeded)
    {
        JqRunResult run = JqRun.EachText(texts: JqStreamReader.Read(input), program: FieldA);

        Assert.Equal(expected: (output, succeeded), actual: (run.Output, run.Succeeded));
    }

    [Fact]
    public static void KeepsWhatARunPrintedBeforeItFailed()
    {
        JqRunResult run = JqRun.EachText(texts: JqStreamReader.Read("[1,2,\"x\",3]"), program: static (input, output) =>
        {
            foreach (JqValue item in input.Items)
            {
                output.Add(item.Kind == JqKind.NUMBER ? JqRun.Raw(item) : throw new JqException("not a number"));
            }
        });

        Assert.Equal(expected: ("1\n2\n", false), actual: (run.Output, run.Succeeded));
    }

    [Fact]
    public static async Task PrintsTenThousandLevelsOnADeepStackAsync()
    {
        string text = new string(c: '[', count: 10000) + new string(c: ']', count: 10000);

        string printed = await JqDeepThread.RunAsync(() => JqFormatter.ToJson(JqStreamReader.Read(text).Values[0]));

        Assert.Equal(expected: text, actual: printed);
    }

    [Fact]
    public static async Task HandsOnWhatTheWorkThrowsAsync()
    {
        JqException thrown = await Assert.ThrowsAsync<JqException>(() =>
            JqDeepThread.RunAsync<string>(static () => throw new JqException("failed"))
        );

        Assert.Equal(expected: "failed", actual: thrown.Message);
    }

    // The same for a caller that is not async: the thread joined
    [Fact]
    public static void PrintsTenThousandLevelsOnADeepStackToTheEnd()
    {
        string text = new string(c: '[', count: 10000) + new string(c: ']', count: 10000);

        string printed = JqDeepThread.RunToEnd(() => JqFormatter.ToJson(JqStreamReader.Read(text).Values[0]));

        Assert.Equal(expected: text, actual: printed);
    }

    [Fact]
    public static void ThrowsWhatTheWorkThrewAgain()
    {
        JqException thrown = Assert.Throws<JqException>(() =>
            JqDeepThread.RunToEnd<string>(static () => throw new JqException("failed"))
        );

        Assert.Equal(expected: "failed", actual: thrown.Message);
    }

    private static void FieldA(JqValue input, ICollection<string> output)
    {
        output.Add(JqRun.Raw(JqOps.Field(value: input, name: "a")));
    }
}
