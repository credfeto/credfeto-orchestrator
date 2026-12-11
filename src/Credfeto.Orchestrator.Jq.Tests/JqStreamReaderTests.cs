using System.Linq;
using System.Threading;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

// What jq 1.8.2 makes of each stream, probed with jq -c . (every text it prints, then whether it read to the end)
public sealed class JqStreamReaderTests : TestBase
{
    [Theory]
    [InlineData("", "", true)]
    [InlineData(" \t\r\n", "", true)]
    [InlineData("1[\"a\"]", "1|[\"a\"]", true)]
    [InlineData("\"a\"\"b\"", "\"a\"|\"b\"", true)]
    [InlineData("true[\"x\"] null{}", "true|[\"x\"]|null|{}", true)]
    [InlineData("[1]2 [\"b\"]", "[1]|2|[\"b\"]", true)]
    [InlineData(
        "[+1, .5, 1., 01, -0, 1E5, 1e-400, 1.e1, -.5, 0.0, 1000e-3]",
        "[1,0.5,1,1,-0,1E+5,1E-400,1E+1,-0.5,0.0,1.000]",
        true
    )]
    [InlineData(
        "[Infinity, -inf, INF, NaN, -nan, sNaN, nan, +nan]",
        "[1.7976931348623157e+308,-1.7976931348623157e+308,1.7976931348623157e+308,null,null,null,null,null]",
        true
    )]
    [InlineData(
        "[1e1000000000, 9.9e999999999, 0e1000000000, -0e5, 1e99999999999, 1e-1000000100]",
        "[1.7976931348623157e+308,9.9E+999999999,0E+999999999,-0E+5,1.7976931348623157e+308,1E-1000000100]",
        true
    )]
    [InlineData("[\"\\udc00x\", \"\\ud83d\\ude00\", \"\\u00E9\\/\"]", "[\"\uFFFDx\",\"\U0001F600\",\"\u00e9/\"]", true)]
    [InlineData("{\"a\":1,\"b\":2,\"a\":3,\"c\":4,\"b\":5}", "{\"a\":3,\"b\":5,\"c\":4}", true)]
    [InlineData("[\"\\ud800\"]", "", false)]
    [InlineData("[\"\\ud800\\u0041\"]", "", false)]
    [InlineData("[\"\\uDE00\\uD83D\"]", "", false)]
    [InlineData("[\"x\"],[\"y\"]", "[\"x\"]", false)]
    [InlineData("[\"x\"]] [\"y\"]", "[\"x\"]", false)]
    [InlineData("[\"a\tb\"]", "", false)]
    [InlineData("[1]\f[\"x\"]", "[1]", false)]
    [InlineData("truefalse", "", false)]
    [InlineData("[NaN12]", "", false)]
    [InlineData("[infinit]", "", false)]
    [InlineData("[-]", "", false)]
    [InlineData("[1e]", "", false)]
    [InlineData("[0x1]", "", false)]
    [InlineData("[1,]", "", false)]
    [InlineData("{\"a\" 1}", "", false)]
    [InlineData("{1:2}", "", false)]
    [InlineData("[1 2]", "", false)]
    [InlineData("[\"\\x\"]", "", false)]
    [InlineData("[\"a\"", "", false)]
    [InlineData("[[1,2],3]junk", "[[1,2],3]", false)]
    public static void ReadsAStreamAsJqDoes(string text, string values, bool complete)
    {
        JqInput input = JqStreamReader.Read(text);

        Assert.Equal(expected: values, actual: string.Join(separator: '|', input.Values.Select(JqFormatter.ToJson)));
        Assert.Equal(expected: complete, actual: input.Complete);
    }

    [Theory]
    [InlineData(10000, true)]
    [InlineData(10001, false)]
    public static void NestsAtMostTenThousandDeep(int depth, bool complete)
    {
        string text = new string(c: '[', count: depth) + new string(c: ']', count: depth);
        JqInput? input = null;
        Thread reader = new(start: () => input = JqStreamReader.Read(text), maxStackSize: 256 * 1024 * 1024);
        reader.Start();
        reader.Join();

        Assert.Equal(expected: complete, actual: input?.Complete);
        Assert.Equal(expected: complete ? 1 : 0, actual: input?.Values.Count);
    }
}
