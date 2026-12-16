using System;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Config.Tests;

public sealed class EnvFileAnswerTests : TestBase
{
    [Fact]
    public static void AnEmptyFileSetsNothing()
    {
        Assert.Equal(expected: string.Empty, actual: Answer(string.Empty));
    }

    [Fact]
    public static void EachSettingIsSetInTheFilesOrder()
    {
        string answer = Answer("GIT_USER_NAME=Bot\nDISCORD_WEBHOOK=https://hook/1\nORCHESTRATOR_SKIP_REPOS=a b\n");

        Assert.Equal(
            expected: "set GIT_USER_NAME=Bot\nset DISCORD_WEBHOOK_URL=https://hook/1\nset ORCHESTRATOR_SKIP_REPOS=a b\n",
            actual: answer
        );
    }

    [Theory]
    [InlineData("DISCORD_WEBHOOK_BLOCKED=x", "set DISCORD_WEBHOOK_URL_BLOCKED=x\n")]
    [InlineData("DISCORD_WEBHOOK_BLOCKED_ISSUE=x", "set DISCORD_WEBHOOK_URL_BLOCKED_ISSUE=x\n")]
    [InlineData("DISCORD_WEBHOOK_BLOCKED_PR=x", "set DISCORD_WEBHOOK_URL_BLOCKED_PR=x\n")]
    [InlineData("DISCORD_WEBHOOK_AWAITING_APPROVAL=x", "set DISCORD_WEBHOOK_URL_AWAITING_APPROVAL=x\n")]
    [InlineData("DISCORD_WEBHOOK_PERMISSIONS=x", "set DISCORD_WEBHOOK_URL_PERMISSIONS=x\n")]
    [InlineData("DISCORD_WEBHOOK_SLOW_PULL=x", "set DISCORD_WEBHOOK_URL_SLOW_PULL=x\n")]
    [InlineData("GIT_USER_EMAIL=a@b", "set GIT_USER_EMAIL=a@b\n")]
    [InlineData("GIT_SIGNING_KEY=ABC", "set GIT_SIGNING_KEY=ABC\n")]
    [InlineData("WHITELISTED_USERS=a,b", "set WHITELISTED_USERS=a,b\n")]
    [InlineData("TRUSTED_APPS=x[bot]", "set TRUSTED_APPS=x[bot]\n")]
    [InlineData("ORCHESTRATOR_CONTAINER_MEMORY=4g", "set ORCHESTRATOR_CONTAINER_MEMORY=4g\n")]
    [InlineData("ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB=512", "set ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB=512\n")]
    public static void EachNameSetsItsVariable(string line, string expected)
    {
        Assert.Equal(expected: expected, actual: Answer(line + "\n"));
    }

    [Theory]
    [InlineData("export GIT_USER_NAME=x")]
    [InlineData(" GIT_USER_NAME=x")]
    [InlineData("GIT_USER_NAME =x")]
    [InlineData("GIT_USER_NAMES=x")]
    [InlineData("GIT_USER_NAME")]
    [InlineData("# GIT_USER_NAME=x")]
    [InlineData("OTHER=x")]
    public static void ALineNotStartingWithANameAndEqualsIsIgnored(string line)
    {
        Assert.Equal(expected: string.Empty, actual: Answer(line + "\n"));
    }

    [Theory]
    [InlineData("\"quoted\"", "quoted")]
    [InlineData("'single'", "single")]
    [InlineData("\"\"", "")]
    [InlineData("\"", "\"")]
    [InlineData("\"mixed'", "\"mixed'")]
    [InlineData("\"a\"b\"", "a\"b")]
    [InlineData("\"crlf\"\r", "crlf")]
    [InlineData("plain\r", "plain")]
    [InlineData("two\r\r", "two\r")]
    [InlineData("\"in\rside\"", "in\rside")]
    [InlineData("  spaced  ", "  spaced  ")]
    [InlineData("back\\slash", "back\\slash")]
    [InlineData("a=b=c", "a=b=c")]
    public static void TheValueLosesOneCarriageReturnThenOnePairOfQuotes(string value, string expected)
    {
        Assert.Equal(expected: "set GIT_USER_NAME=" + expected + "\n", actual: Answer("GIT_USER_NAME=" + value + "\n"));
    }

    [Fact]
    public static void ALaterLineWins()
    {
        Assert.Equal(
            expected: "set GIT_USER_NAME=first\nset GIT_USER_NAME=second\n",
            actual: Answer("GIT_USER_NAME=first\nGIT_USER_NAME=second\n")
        );
    }

    [Fact]
    public static void TheLastLineCountsWithoutANewline()
    {
        Assert.Equal(expected: "set GIT_USER_NAME=last\n", actual: Answer("GIT_USER_NAME=last"));
    }

    [Fact]
    public static void NulBytesAreDropped()
    {
        Assert.Equal(expected: "set GIT_USER_NAME=ab\n", actual: Answer("GIT_\0USER_NAME=a\0b\n"));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("90")]
    [InlineData("\"1440\"")]
    public static void APositiveIntegerTimeoutIsSet(string value)
    {
        Assert.Equal(
            expected: "set CI_CHECK_TIMEOUT_MINUTES=" + value.Trim('"') + "\n",
            actual: Answer("CI_CHECK_TIMEOUT_MINUTES=" + value + "\n")
        );
    }

    [Theory]
    [InlineData("0")]
    [InlineData("012")]
    [InlineData("-5")]
    [InlineData("")]
    [InlineData("1 ")]
    [InlineData("one")]
    [InlineData("١")]
    public static void AnyOtherTimeoutIsWarnedAboutAndIgnored(string value)
    {
        Assert.Equal(
            expected: "warn CI_CHECK_TIMEOUT_MINUTES must be a positive integer; ignoring '" + value + "'\n",
            actual: Answer("CI_CHECK_TIMEOUT_MINUTES=" + value + "\n")
        );
    }

    [Theory]
    [InlineData("abc.DEF_123~+/=-")]
    [InlineData("")]
    public static void ATokenOfToken68CharactersIsSet(string value)
    {
        Assert.Equal(expected: "set KB_MCP_TOKEN=" + value + "\n", actual: Answer("KB_MCP_TOKEN=" + value + "\n"));
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("café")]
    [InlineData("semi;colon")]
    public static void ATokenWithAnyOtherCharacterIsWarnedAboutAndSetEmpty(string value)
    {
        Assert.Equal(
            expected: "warn KB_MCP_TOKEN in .env holds characters a bearer token cannot contain; ignoring it\n"
                + "set KB_MCP_TOKEN=\n",
            actual: Answer("KB_MCP_TOKEN=" + value + "\n")
        );
    }

    [Fact]
    public static void GitHubHostAndTokenAreExportedLast()
    {
        Assert.Equal(
            expected: "set GIT_USER_NAME=x\nexport GH_HOST=proxy.example\nexport GH_ENTERPRISE_TOKEN=t\n",
            actual: Answer("GH_HOST=Proxy.Example\nGH_TOKEN=t\nGIT_USER_NAME=x\n")
        );
    }

    [Theory]
    [InlineData("github.com")]
    [InlineData("GitHub.COM")]
    [InlineData("api.github.com")]
    [InlineData("API.GITHUB.COM")]
    public static void GitHubItselfAlsoExportsTheToken(string host)
    {
        Assert.Equal(
            expected: "export GH_HOST=github.com\nexport GH_ENTERPRISE_TOKEN=t\nexport GH_TOKEN=t\n",
            actual: Answer("GH_HOST=" + host + "\nGH_TOKEN=t\n")
        );
    }

    [Theory]
    [InlineData("GH_HOST=h\n")]
    [InlineData("GH_TOKEN=t\n")]
    [InlineData("GH_HOST=\nGH_TOKEN=t\n")]
    [InlineData("GH_HOST=h\nGH_TOKEN=''\n")]
    public static void NothingIsExportedWithoutBothHostAndToken(string content)
    {
        Assert.Equal(expected: string.Empty, actual: Answer(content));
    }

    [Fact]
    public static void AHostOutsideAsciiIsRefused()
    {
        byte[]? answer = EnvFileAnswer.Answer(
            content: Encoding.UTF8.GetBytes("GH_HOST=hé.example\nGH_TOKEN=t\n"),
            refusal: out string refusal
        );

        Assert.Null(answer);
        Assert.False(condition: string.IsNullOrEmpty(refusal), userMessage: "the refusal is explained");
    }

    [Fact]
    public static void AHostOutsideAsciiWithNoTokenIsNotRefused()
    {
        Assert.Equal(expected: string.Empty, actual: Answer("GH_HOST=hé\n"));
    }

    [Fact]
    public static void BytesThatAreNotUtf8ArePrintedUntouched()
    {
        byte[] content = [.. "GIT_USER_NAME="u8, 0xFF, 0xC3, .. "\n"u8];

        byte[]? answer = EnvFileAnswer.Answer(content: content, refusal: out _);

        Assert.NotNull(answer);
        Assert.Equal(expected: [.. "set GIT_USER_NAME="u8, 0xFF, 0xC3, .. "\n"u8], actual: answer);
    }

    [Fact]
    public static void EveryVariableIsListed()
    {
        Assert.Contains(
            expected: "DISCORD_WEBHOOK_URL",
            collection: EnvFileAnswer.Variables,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(expected: "GH_TOKEN", collection: EnvFileAnswer.Variables, comparer: StringComparer.Ordinal);
        Assert.DoesNotContain(
            expected: "DISCORD_WEBHOOK",
            collection: EnvFileAnswer.Variables,
            comparer: StringComparer.Ordinal
        );
    }

    private static string Answer(string content)
    {
        byte[]? answer = EnvFileAnswer.Answer(content: Encoding.UTF8.GetBytes(content), refusal: out string refusal);

        Assert.NotNull(answer);
        Assert.Equal(expected: string.Empty, actual: refusal);

        return Encoding.UTF8.GetString(answer);
    }
}
