using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The secret-file patterns matched as bash's [[ name == pattern ]] matches an unquoted pattern (slice 127 of 128 of
// #252)
public sealed class SessionGlobTests : TestBase
{
    [Theory]
    [InlineData("*.pem", "server.pem", true)]
    [InlineData("*.pem", "server.pem.bak", false)]
    [InlineData(".env", ".env", true)]
    [InlineData(".env*", ".env.local", true)]
    [InlineData("id_?sa", "id_rsa", true)]
    [InlineData("id_?sa", "id_sa", false)]
    [InlineData("key[0-9]", "key7", true)]
    [InlineData("key[!0-9]", "key7", false)]
    [InlineData("key[^0-9]", "keyx", true)]
    [InlineData("a\\*b", "a*b", true)]
    [InlineData("a\\*b", "axb", false)]
    [InlineData("[abc", "[abc", true)]
    [InlineData("*", "", true)]
    [InlineData("credentials*.json", "credentials-prod.json", true)]
    public static void APatternMatchesAsBashMatchesIt(string pattern, string name, bool expected)
    {
        Assert.Equal(expected: expected, actual: SessionGlob.Matches(pattern: pattern, text: name));
    }
}
