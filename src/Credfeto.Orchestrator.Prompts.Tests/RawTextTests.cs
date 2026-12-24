using System;
using System.Security.Cryptography;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Prompts.Tests;

public sealed class RawTextTests : TestBase
{
    [Fact]
    public void EveryByteComesBackAsItselfAlone()
    {
        for (int value = 0; value < 256; value++)
        {
            byte[] bytes = [(byte)value];

            Assert.Equal(expected: bytes, actual: RawText.Encode(RawText.Decode(bytes)));
        }
    }

    [Fact]
    public void ScrambledBytesComeBackUnchanged()
    {
        for (int round = 0; round < 2000; round++)
        {
            byte[] bytes = SHA256.HashData(BitConverter.GetBytes(round))[..(round % 33)];

            Assert.Equal(expected: bytes, actual: RawText.Encode(RawText.Decode(bytes)));
        }
    }

    [Theory]
    [InlineData("plain ascii")]
    [InlineData("café \u2014 中")]
    [InlineData("\U0001F600 and \U00010080")]
    [InlineData("� stays")]
    public static void Utf8TextIsReadAsIs(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);

        Assert.Equal(expected: text, actual: RawText.Decode(bytes));
        Assert.Equal(expected: bytes, actual: RawText.Encode(text));
    }

    [Theory]
    [InlineData("ff", "\uDCFF")]
    [InlineData("61e28262", "a\uDCE2\uDC82b")]
    [InlineData("c0af", "\uDCC0\uDCAF")]
    [InlineData("eda080", "\uDCED\uDCA0\uDC80")]
    [InlineData("f090828080", "\U00010080\uDC80")]
    public static void EachByteThatIsNotUtf8IsKeptAsALoneSurrogate(string hex, string text)
    {
        byte[] bytes = Convert.FromHexString(hex);

        Assert.Equal(expected: text, actual: RawText.Decode(bytes));
        Assert.Equal(expected: bytes, actual: RawText.Encode(text));
    }
}
