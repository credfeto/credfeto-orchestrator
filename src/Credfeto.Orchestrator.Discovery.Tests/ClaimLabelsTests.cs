using Credfeto.Orchestrator.Jq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discovery.Tests;

// The claim label check (#2193), case for case with the bats tests of item_json_claimed_by_another, issue_assigned_to_another
// and pr_json_assigned_to_another; test/fixtures/discovery-parity.json's claimLabel cases check both against the same
// golden answers
public sealed class ClaimLabelsTests : TestBase
{
    [Theory]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:someone\"}],\"assignees\":[]}", "testuser")]
    [InlineData(
        "{\"labels\":[{\"name\":\"CLAIMED-BY:Someone\"}],\"assignees\":[{\"login\":\"testuser\"}]}",
        "testuser"
    )]
    [InlineData("{\"labels\":[{\"name\":\"Claimed-By:SOMEONE\"}]}", "TestUser")]
    [InlineData(
        "{\"labels\":[{\"name\":\"claimed-by:credfeto\"}],\"assignees\":[{\"login\":\"credfeto\"}]}",
        "testuser"
    )]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:testuser\"},{\"name\":\"claimed-by:someone\"}]}", "testuser")]
    [InlineData("{\"labels\":{\"a\":{\"name\":\"claimed-by:someone\"}}}", "testuser")]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:someone\"},3]}", "testuser")]
    [InlineData("{\"labels\":[null,{\"name\":5},{\"name\":\"claimed-by:someone\"}]}", "testuser")]
    public static void AnotherLoginsClaimIsAClaim(string item, string me)
    {
        Assert.True(condition: ClaimLabels.ClaimedByAnother(item: JqParser.Parse(item), me: me), userMessage: item);
    }

    [Theory]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:TestUser\"}],\"assignees\":[]}", "testuser")]
    [InlineData("{\"labels\":[{\"name\":\"Claimed-By:TESTUSER\"}]}", "testuser")]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:testuser\"}]}", "TESTUSER")]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:\"}]}", "testuser")]
    [InlineData("{\"labels\":[{\"name\":\"claimed by someone\"}]}", "testuser")]
    [InlineData("{\"labels\":[{\"name\":\"not-claimed-by:someone\"}]}", "testuser")]
    [InlineData("{\"labels\":[{\"name\":\"CLA\\u0130MED-BY:someone\"}]}", "testuser")]
    [InlineData("{\"labels\":[],\"assignees\":[{\"login\":\"someone\"}]}", "testuser")]
    [InlineData("{}", "testuser")]
    [InlineData("null", "testuser")]
    [InlineData("{\"labels\":null}", "testuser")]
    [InlineData("{\"labels\":\"claimed-by:someone\"}", "testuser")]
    [InlineData("{\"labels\":[3,{\"name\":\"claimed-by:someone\"}]}", "testuser")]
    [InlineData("{\"labels\":[\"claimed-by:someone\"]}", "testuser")]
    [InlineData("{\"labels\":[{\"name\":[\"claimed-by:someone\"]}]}", "testuser")]
    [InlineData("{\"labels\":[{\"name\":false},{\"name\":null},{}]}", "testuser")]
    public static void ItsOwnClaimOrNoClaimIsNot(string item, string me)
    {
        Assert.False(condition: ClaimLabels.ClaimedByAnother(item: JqParser.Parse(item), me: me), userMessage: item);
    }

    [Theory]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:B\\u00d6T\"}]}", true)]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:B\\u00f6T\"}]}", false)]
    public static void OnlyAsciiLettersAreComparedWithoutRegardToCase(string item, bool expected)
    {
        Assert.Equal(expected: expected, actual: ClaimLabels.ClaimedByAnother(item: JqParser.Parse(item), me: "böt"));
    }
}
