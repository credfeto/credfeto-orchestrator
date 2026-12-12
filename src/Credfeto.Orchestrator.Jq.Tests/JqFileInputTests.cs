using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

// What jq 1.8.2 makes of a file's bytes, probed with jq -c . <file> (every text it prints, then whether it read to the
// end). A file here is a string of one character a byte.
public sealed class JqFileInputTests : TestBase
{
    [Theory]
    [InlineData("", "", true)]
    [InlineData("\u00EF\u00BB\u00BF", "", true)]
    [InlineData("\u00EF\u00BB\u00BF[1]", "[1]", true)]
    [InlineData("\u00EF", "", true)]
    [InlineData("\u00EF\u00BB", "", true)]
    [InlineData("\u00EF\u00BB\n", "", false)]
    [InlineData("\u00EF1", "", false)]
    [InlineData("\u00EF\u00BB\u00BF\u00EF\u00BB\u00BF1", "", false)]
    [InlineData("1\u00EF\u00BB\u00BF", "", false)]
    [InlineData("[1]\u00FF", "[1]", false)]
    [InlineData("1\u00002\u00FF 3", "1|3", true)]
    [InlineData("[\"\u00C3\u00A9\"]", "[\"\u00C3\u00A9\"]", true)]
    [InlineData("[\"\u00FF\"]", "[\"\u00EF\u00BF\u00BD\"]", true)]
    [InlineData("[\"\u00C0\u0080\"]", "[\"\u00EF\u00BF\u00BD\u00EF\u00BF\u00BD\"]", true)]
    [InlineData("[\"\u00ED\u00A0\u0080\"]", "[\"\u00EF\u00BF\u00BD\"]", true)]
    [InlineData("[\"\u00F0\\n\"]", "[\"\u00EF\u00BF\u00BD\"]", true)]
    [InlineData("[\"\u00F0\\n!\"]", "[\"\u00EF\u00BF\u00BD\"]", true)]
    [InlineData("[\"\u00F0\\n!!\"]", "[\"\u00EF\u00BF\u00BD\\n!!\"]", true)]
    [InlineData("[\"\u00E2\u0082\\u00ac\"]", "[\"\u00EF\u00BF\u00BD\u00C2\u00AC\"]", true)]
    [InlineData("[\"\u00E2\\u0082\u00AC\"]", "[\"\u00EF\u00BF\u00BD\u00C2\u0082\u00EF\u00BF\u00BD\"]", true)]
    [InlineData("[\"\\udc00\"]", "[\"\u00EF\u00BF\u00BD\"]", true)]
    [InlineData("[\"\u00F0\u009F\u0098\"]", "[\"\u00EF\u00BF\u00BD\"]", true)]
    [InlineData("[\"a\u0000\"]", "", false)]
    [InlineData("[\"a\u001F\"]", "", false)]
    [InlineData("[\"a\u007F\"]", "[\"a\\u007f\"]", true)]
    [InlineData("[\"\\\u00C3\u00A9\"]", "", false)]
    public static void ReadsAFileAsJqDoes(string file, string values, bool complete)
    {
        JqInput input = JqFileInput.Read(Encoding.Latin1.GetBytes(file));

        Assert.Equal(
            expected: values,
            actual: string.Join(separator: '|', input.Values.Select(static value => Bytes(JqFormatter.ToJson(value))))
        );
        Assert.Equal(expected: complete, actual: input.Complete);
    }

    // The UTF-8 bytes of the text, one character a byte
    private static string Bytes(string text)
    {
        return Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text));
    }
}
