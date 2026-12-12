using System.Linq;
using System.Threading;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

// What jq 1.8.2 makes of each stream, probed with jq -c . (every text it prints, then whether it read to the end). A
// top-level literal completed by the character that is an error is lost with it (1, prints nothing; 1 , prints 1)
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
    [InlineData("1,", "", false)]
    [InlineData("1]", "", false)]
    [InlineData("1}", "", false)]
    [InlineData("1:", "", false)]
    [InlineData("true}", "", false)]
    [InlineData("null,", "", false)]
    [InlineData("nan]", "", false)]
    [InlineData("2 1,", "2", false)]
    [InlineData("1 ,", "1", false)]
    [InlineData("1\n]", "1", false)]
    [InlineData("\"a\",", "\"a\"", false)]
    [InlineData("[1],", "[1]", false)]
    [InlineData("{}:", "{}", false)]
    [InlineData("1{}", "1|{}", true)]
    [InlineData("1\"x\"", "1|\"x\"", true)]
    [InlineData("[nAn, NAN, nan0, -nan00, snan0]", "[null,null,null,null,null]", true)]
    [InlineData(
        "[1e-1147483646, 1e-1147483647, 15e-1147483647, 25e-1147483647, -25e-1147483647, 99e-1147483647]",
        "[1E-1147483646,0E-1147483646,2E-1147483646,3E-1147483646,-3E-1147483646,1.0E-1147483645]",
        true
    )]
    [InlineData(
        "[12345e-1147483648, 4e-1147483647, 5e-1147483647, 0.5e-1147483646, 149e-1147483648, 1.0e-1147483646]",
        "[1.23E-1147483644,0E-1147483646,1E-1147483646,1E-1147483646,1E-1147483646,1E-1147483646]",
        true
    )]
    [InlineData(
        "[1e-1999999999, 1e-99999999999999999999, -0e-1147483647, 0.000e-1147483640, 999e-1147483649]",
        "[0E-1147483646,0E-1147483646,-0E-1147483646,0E-1147483643,1E-1147483646]",
        true
    )]
    [InlineData("[nan1]", "", false)]
    [InlineData("[nul]", "", false)]
    [InlineData("[n]", "", false)]
    [InlineData("['a']", "", false)]
    [InlineData("1\u00002 [3\u0000x]", "1|[3]", true)]
    [InlineData("[\u00001]", "", false)]
    [InlineData("[null\u0000]", "", false)]
    [InlineData("[tr\u0000ue]", "", false)]
    [InlineData("[\"a\" \"b\"]", "", false)]
    [InlineData("{\"a\":}", "", false)]
    [InlineData("{\"a\",\"b\"}", "", false)]
    [InlineData("[1}", "", false)]
    [InlineData("{\"a\":1]", "", false)]
    [InlineData("{\"a\":1,}", "", false)]
    [InlineData("[\"\\u12\"]", "", false)]
    [InlineData("[\"\\u12G4\"]", "", false)]
    [InlineData("[\"\\u0000\\u007f\"]", "[\"\\u0000\\u007f\"]", true)]
    public static void ReadsAStreamAsJqDoes(string text, string values, bool complete)
    {
        JqInput input = JqStreamReader.Read(text);

        Assert.Equal(expected: values, actual: string.Join(separator: '|', input.Values.Select(JqFormatter.ToJson)));
        Assert.Equal(expected: complete, actual: input.Complete);
    }

    [Theory]
    [InlineData(5000, true)]
    [InlineData(5001, false)]
    public static void NestsObjectsAtMostFiveThousandDeepAsEachKeyTakesALevel(int depth, bool complete)
    {
        string text =
            string.Concat(Enumerable.Repeat(element: "{\"a\":", count: depth)) + "1" + new string(c: '}', count: depth);
        JqInput? input = null;
        Thread reader = new(start: () => input = JqStreamReader.Read(text), maxStackSize: 256 * 1024 * 1024);
        reader.Start();
        reader.Join();

        Assert.Equal(expected: complete, actual: input?.Complete);
        Assert.Equal(expected: complete ? 1 : 0, actual: input?.Values.Count);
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
