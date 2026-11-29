using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class ShellQuotingTests : TestBase
{
    [Theory]
    [InlineData("main", "main")]
    [InlineData("origin/feat/1-x", "origin/feat/1-x")]
    [InlineData("git@github.com:org/repo.git", "git@github.com:org/repo.git")]
    [InlineData("a=b,c+d%e_f", "a=b,c+d%e_f")]
    [InlineData("", "''")]
    [InlineData("a b", "'a b'")]
    [InlineData("it's", @"'it'\''s'")]
    [InlineData("$HOME", "'$HOME'")]
    [InlineData("caf\u00e9", "'caf\u00e9'")]
    [InlineData("a*b", "'a*b'")]
    [InlineData("~/x", "'~/x'")]
    public static void AWordIsQuotedOnlyWhenAShellWouldNeedIt(string word, string expected)
    {
        Assert.Equal(expected: expected, actual: ShellQuoting.Quote(word));
    }

    [Fact]
    public static void WordsAreJoinedBySpacesEachQuotedOnItsOwn()
    {
        Assert.Equal(
            expected: "git -C '/work/my repo' checkout main",
            actual: ShellQuoting.Join(["git", "-C", "/work/my repo", "checkout", "main"])
        );
    }
}
