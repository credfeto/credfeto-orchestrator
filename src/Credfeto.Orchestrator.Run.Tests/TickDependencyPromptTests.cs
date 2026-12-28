using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// pr_should_use_dependency_prompt (slice 128 of 128 of #252): the verify-only prompt only for a dependency branch with
// nothing a human or the full flow must handle
public sealed class TickDependencyPromptTests : TestBase
{
    private const string PLAIN = """{"headRefName":"renovate/x","files":[],"statusCheckRollup":[]}""";

    private const string DEPENDABOT_OWN =
        """{"headRefName":"dependabot/nuget/x","commits":[{"authors":[{"login":"dependabot[bot]"}]}]}""";

    private const string DEPENDABOT_PUSHED =
        """{"headRefName":"dependabot/nuget/x","commits":[{"authors":[{"login":"dependabot[bot]"}]},"""
        + """{"authors":[{"login":"someone"}]}]}""";

    private const string DEPENDABOT_BY_EMAIL =
        """{"headRefName":"dependabot/nuget/x","commits":[{"authors":"""
        + """[{"email":"49699333+Dependabot[bot]@users.noreply.github.com","login":""}]}]}""";

    [Theory]
    [InlineData("true", "false,false,false,false", PLAIN, false, true)]
    [InlineData("false", "false,false,false,false", PLAIN, false, false)]
    [InlineData("true", "false,false,false,false", PLAIN, true, false)]
    [InlineData("true", "true,false,false,false", PLAIN, false, false)]
    [InlineData("true", "unknown,false,false,false", PLAIN, false, false)]
    [InlineData("true", "false,false,true,false", PLAIN, false, false)]
    [InlineData("true", "false,false,false,true", PLAIN, false, false)]
    [InlineData("true", "false,false,false,unknown", PLAIN, false, true)]
    [InlineData("true", "false,false,false", PLAIN, false, false)]
    [InlineData("true", "false,false,false,false", DEPENDABOT_OWN, false, true)]
    [InlineData("true", "false,false,false,false", DEPENDABOT_PUSHED, false, false)]
    [InlineData("true", "false,false,false,false", DEPENDABOT_BY_EMAIL, false, true)]
    public static void TheDependencyPromptRules(
        string branch,
        string routing,
        string json,
        bool unaddressed,
        bool expected
    )
    {
        Assert.Equal(
            expected: expected,
            actual: TickDependencyPrompt.Applies(
                dependencyBranch: branch,
                routing: routing.Split(','),
                pullRequestJson: json,
                unaddressedComment: unaddressed
            )
        );
    }

    [Theory]
    [InlineData(DEPENDABOT_PUSHED, true)]
    [InlineData(DEPENDABOT_OWN, false)]
    [InlineData("""{"headRefName":"feature/x","commits":[{"authors":[{"login":"someone"}]}]}""", false)]
    [InlineData("""{"headRefName":"dependabot/x"}""", false)]
    [InlineData("not json", false)]
    public static void ADependabotPullRequestSomeoneElsePushedToIsOwned(string json, bool expected)
    {
        Assert.Equal(expected: expected, actual: TickDependencyPrompt.IsOwnedDependabot(json));
    }
}
