using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class IssueBranchPatternTests : TestBase
{
    [Theory]
    [InlineData("feat/12", "12", StaleBranchMatch.MATCH)]
    [InlineData("feat/12-x", "12", StaleBranchMatch.MATCH)]
    [InlineData("Feat/12_x", "12", StaleBranchMatch.MATCH)]
    [InlineData("feat/12/x", "12", StaleBranchMatch.MATCH)]
    [InlineData("feat/120", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("feat/112", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("feat2/12", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("/12", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("12", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("a/b/12", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("fe-at/12", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("fé/12", "12", StaleBranchMatch.LOCALE_DEPENDENT)]
    [InlineData("fé/120", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("fé/13", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("f-é/12", "12", StaleBranchMatch.NO_MATCH)]
    [InlineData("feat/12²", "12", StaleBranchMatch.LOCALE_DEPENDENT)]
    [InlineData("feat/12-é", "12", StaleBranchMatch.MATCH)]
    [InlineData("feat/1²", "12", StaleBranchMatch.NO_MATCH)]
    public static void TheIssueBranchRegexIsMatchedAsBashMatchesItInEveryLocale(
        string branch,
        string issue,
        StaleBranchMatch expected
    )
    {
        StaleBranchMatch match = IssueBranchPattern.Match(
            branch: Encoding.UTF8.GetBytes(branch),
            issue: Encoding.ASCII.GetBytes(issue)
        );

        Assert.Equal(expected: expected, actual: match);
    }

    // Each name as printf %b text, and whether bash 5.3 matched it in C, C.UTF-8 and en_US.UTF-8 (en_GB.UTF-8 answers
    // as en_US.UTF-8): probed with LC_ALL=<locale> bash -c '[[ $name =~ ^[A-Za-z]+/12([^0-9]|$) ]]'
    [Theory]
    [InlineData("feat/12", true, true, true)]
    [InlineData("feat/120", false, false, false)]
    [InlineData("f\\xc3\\xa9/12", false, false, true)]
    [InlineData("\\xc2\\xaa/12", false, false, true)]
    [InlineData("x\\xc2\\xb2/12", false, false, false)]
    [InlineData("feat/12\\xc2\\xb2", true, true, false)]
    [InlineData("feat/12\\xd9\\xa3", true, true, false)]
    [InlineData("feat/12\\xef\\xbc\\x95", true, true, false)]
    [InlineData("feat/12\\xc3\\xa9", true, true, true)]
    [InlineData("feat/12\\xff", true, false, false)]
    [InlineData("feat/12\\x80", true, false, false)]
    [InlineData("feat/12\\xc3", true, false, false)]
    [InlineData("feat/12\\xe2\\x82", true, false, false)]
    [InlineData("feat/12\\xc3x", true, false, false)]
    [InlineData("feat/12\\xc0\\x80", true, false, false)]
    [InlineData("feat/12\\xe0\\x80\\x80", true, false, false)]
    [InlineData("feat/12\\xed\\xa0\\x80", true, false, false)]
    [InlineData("feat/12\\xed\\x9f\\xbf", true, true, true)]
    [InlineData("feat/12\\xf4\\x90\\x80\\x80", true, true, true)]
    [InlineData("feat/12\\xf5\\x80\\x80\\x80", true, true, true)]
    [InlineData("feat/12\\xf8\\x88\\x80\\x80\\x80", true, true, true)]
    [InlineData("feat/12\\xf8\\x80\\x80\\x80\\x80", true, false, false)]
    [InlineData("feat/12\\xfd\\xbf\\xbf\\xbf\\xbf\\xbf", true, true, true)]
    [InlineData("feat/12\\xef\\xbf\\xbf", true, true, true)]
    [InlineData("feat/12-\\xff", true, true, true)]
    [InlineData("feat/12x\\xc3", true, true, true)]
    [InlineData("f\\xff/12", false, false, false)]
    [InlineData("f\\xc3/12", false, false, false)]
    [InlineData("fe\\xc0\\x80at/12", false, false, false)]
    [InlineData("\\xff/12", false, false, false)]
    public static void ToldTheLocaleTheRegexIsMatchedAsBashMatchesItThere(
        string branch,
        bool inC,
        bool inCUtf8,
        bool inEnglish
    )
    {
        byte[] name = PrintfEscapes.Decode(branch);
        byte[] issue = "12"u8.ToArray();

        Assert.Equal(
            expected: (inC, inCUtf8, inEnglish),
            actual: (
                IssueBranchPattern.Matches(branch: name, issue: issue, locale: GitTextLocale.BYTES),
                IssueBranchPattern.Matches(branch: name, issue: issue, locale: GitTextLocale.UTF8),
                IssueBranchPattern.Matches(branch: name, issue: issue, locale: GitTextLocale.UTF8_ENGLISH)
            )
        );
    }

    [Theory]
    [InlineData("12", true)]
    [InlineData("0", true)]
    [InlineData("", false)]
    [InlineData("1a", false)]
    [InlineData(" 1", false)]
    [InlineData("١", false)]
    public static void AnIssueNumberIsAsciiDigitsOnly(string issue, bool expected)
    {
        Assert.Equal(expected: expected, actual: IssueBranchPattern.IsIssueNumber(issue));
    }
}
