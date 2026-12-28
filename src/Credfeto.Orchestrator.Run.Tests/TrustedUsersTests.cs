using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// trusted_users_from on the entry (slice 127 of 128 of #252): the trusted logins less the trusted Apps, without regard
// to case; anything but a string kept, JSON that is not an array kept as it is, and logins or Apps that are not JSON
// giving nothing
public sealed class TrustedUsersTests : TestBase
{
    [Theory]
    [InlineData("""["owner","Helper-App","other"]""", """["helper-app"]""", """["owner","other"]""")]
    [InlineData("""["owner",3,null]""", """["helper-app"]""", """["owner",3,null]""")]
    [InlineData("""{"a":1}""", """["helper-app"]""", """{"a":1}""")]
    [InlineData("[]", "[]", "[]")]
    [InlineData("not json", "[]", "")]
    [InlineData("""["owner"]""", "{}", "")]
    [InlineData("", "[]", "")]
    public static void TheTrustedUsersAreTheLoginsLessTheApps(string logins, string apps, string expected)
    {
        Assert.Equal(expected: expected, actual: TrustedUsers.From(trustedLogins: logins, trustedAppsJson: apps));
    }
}
