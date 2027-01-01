using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// b64_pton as sshbuf_b64tod uses it: whitespace anywhere, padding only where a group needs it, zero left-over bits,
// and the text a C string
public sealed class SshBase64Tests : TestBase
{
    [Theory]
    [InlineData("", "")]
    [InlineData("YWJj", "616263")]
    [InlineData("YW\nJj", "616263")]
    [InlineData(" Y W J j \r\n", "616263")]
    [InlineData("YWI=", "6162")]
    [InlineData("YQ==", "61")]
    [InlineData("YQ= =", "61")]
    [InlineData("YQ== \n", "61")]
    [InlineData("YWJj\0!!!!", "616263")]
    public static void DecodesAsB64Pton(string text, string hex)
    {
        Assert.Equal(
            expected: hex,
            actual: System.Convert.ToHexStringLower(SshBase64.Decode(Encoding.Latin1.GetBytes(text)) ?? [])
        );
    }

    [Theory]
    [InlineData("YWJ")]
    [InlineData("YQ=")]
    [InlineData("Y===")]
    [InlineData("=")]
    [InlineData("YR==")]
    [InlineData("YWJ=x")]
    [InlineData("YW!j")]
    [InlineData("YWJj-")]
    public static void RefusesWhatB64PtonRefuses(string text)
    {
        Assert.Null(SshBase64.Decode(Encoding.Latin1.GetBytes(text)));
    }
}
