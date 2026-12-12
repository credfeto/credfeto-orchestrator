using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

public sealed class SessionTextLocalesTests : TestBase
{
    [Theory]
    [InlineData("", "", SessionTextLocale.BYTES)]
    [InlineData("C", "POSIX", SessionTextLocale.BYTES)]
    [InlineData("C", "en_US.UTF-8", SessionTextLocale.BYTES)]
    [InlineData("POSIX", "C.utf8", SessionTextLocale.BYTES)]
    [InlineData("C.UTF-8", "C.UTF-8", SessionTextLocale.UTF8)]
    [InlineData("C.utf8", "C", SessionTextLocale.UTF8)]
    [InlineData("en_US.UTF-8", "C", SessionTextLocale.UTF8)]
    [InlineData("en_GB.utf8", "", SessionTextLocale.UTF8)]
    [InlineData("en_US.UTF-8", "en_US.UTF-8", SessionTextLocale.UTF8_ENGLISH)]
    [InlineData("en_GB.UTF-8", "en_GB.UTF-8", SessionTextLocale.UTF8_ENGLISH)]
    [InlineData("C.UTF-8", "en_US.utf8", SessionTextLocale.UTF8_ENGLISH)]
    [InlineData("en_GB.UTF-8", "en_US.UTF-8", SessionTextLocale.UTF8_ENGLISH)]
    [InlineData("en_AU.UTF-8", "en_AU.UTF-8", SessionTextLocale.ASCII)]
    [InlineData("C", "en_NZ.utf8", SessionTextLocale.ASCII)]
    [InlineData("en_US.UTF-8", "en_IE.UTF-8", SessionTextLocale.ASCII)]
    public static void TheCtypeDecidesTheCharactersAndTheCollationTheRanges(
        string ctype,
        string collate,
        SessionTextLocale expected
    )
    {
        Assert.Equal(expected: expected, actual: SessionTextLocales.From(ctype: ctype, collate: collate));
    }

    [Theory]
    [InlineData("tr_TR.UTF-8", "C")]
    [InlineData("C", "et_EE.UTF-8")]
    [InlineData("en_GB.ISO-8859-1", "C")]
    [InlineData("en_GB", "en_GB")]
    [InlineData("en_gb.UTF-8", "C")]
    [InlineData("C.UTF-8@x", "C")]
    public static void AnotherLocaleIsNull(string ctype, string collate)
    {
        Assert.Null(SessionTextLocales.From(ctype: ctype, collate: collate));
    }
}
