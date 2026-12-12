using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class GitTextLocalesTests : TestBase
{
    [Theory]
    [InlineData("", "", GitTextLocale.BYTES)]
    [InlineData("C", "C", GitTextLocale.BYTES)]
    [InlineData("POSIX", "", GitTextLocale.BYTES)]
    [InlineData("C.UTF-8", "C.UTF-8", GitTextLocale.UTF8)]
    [InlineData("C.utf8", "C", GitTextLocale.UTF8)]
    [InlineData("en_US.UTF-8", "C.UTF-8", GitTextLocale.UTF8)]
    [InlineData("en_GB.utf8", "POSIX", GitTextLocale.UTF8)]
    [InlineData("en_US.UTF-8", "en_US.UTF-8", GitTextLocale.UTF8_ENGLISH)]
    [InlineData("en_GB.UTF-8", "en_GB.UTF-8", GitTextLocale.UTF8_ENGLISH)]
    [InlineData("en_GB.utf8", "en_US.utf8", GitTextLocale.UTF8_ENGLISH)]
    [InlineData("C.UTF-8", "en_GB.UTF-8", GitTextLocale.UTF8_ENGLISH)]
    public static void AKnownLocaleIsRead(string ctype, string collate, GitTextLocale expected)
    {
        Assert.Equal(expected: expected, actual: GitTextLocales.From(ctype: ctype, collate: collate));
    }

    [Theory]
    [InlineData("C", "C.UTF-8")]
    [InlineData("C", "en_US.UTF-8")]
    [InlineData("en_AU.UTF-8", "en_AU.UTF-8")]
    [InlineData("en_US.UTF-8", "de_DE.UTF-8")]
    [InlineData("en_US", "en_US")]
    [InlineData("en_US.ISO-8859-1", "C")]
    [InlineData("en_US.UTF-8@euro", "C")]
    [InlineData("c.utf8", "C")]
    [InlineData("tr_TR.UTF-8", "tr_TR.UTF-8")]
    [InlineData(" C", "C")]
    public static void AnyOtherLocaleIsNotOneTheToolKnows(string ctype, string collate)
    {
        Assert.Null(GitTextLocales.From(ctype: ctype, collate: collate));
    }
}
