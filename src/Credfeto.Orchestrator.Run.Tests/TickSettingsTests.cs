using System;
using System.Collections.Generic;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class TickSettingsTests : TestBase
{
    private const string INSTALLED = "/h/.local/state/orchestrator/bin/current/Credfeto.Orchestrator.Cmd";

    [Fact]
    public void WithNothingSetTheSettingsAreLibGlobalsDefaults()
    {
        TickSettings settings = Load(variables: [], env: EnvSettings.None);

        Assert.Equal(expected: "/h/work", actual: settings.Work);
        Assert.Equal(expected: "/h/.local/state/orchestrator", actual: settings.OrchestratorStateDir);
        Assert.Equal(expected: "/h/.config", actual: settings.ConfigDirectory);
        Assert.Equal(expected: "credfeto-orchestrator", actual: settings.OrchestratorCmd);
        Assert.Equal(expected: "/checkout", actual: settings.OrchestratorCheckoutDir);
        Assert.Equal(expected: "/base/containers/base/development-full/claude-hooks", actual: settings.SecretFilesDir);
        Assert.Equal(expected: "5400", actual: settings.AgentTimeoutSecs);
        Assert.Equal(expected: "1200", actual: settings.PrecheckTimeoutSecs);
        Assert.Equal(expected: "900", actual: settings.CodegraphInitTimeoutSecs);
        Assert.Equal(expected: "57", actual: settings.MaxPrTotalInvocations);
        Assert.Equal(expected: "prpixie", actual: settings.PrCreatorLogin);
        Assert.Equal(expected: "3", actual: settings.GhUserRetryAttempts);
        Assert.Equal(expected: "2", actual: settings.GhCollaboratorsRetryDelaySecs);
        Assert.Equal(expected: "", actual: settings.GitUserName);
    }

    [Fact]
    public void TheInstalledToolIsUsedWhenItIsExecutable()
    {
        TickSettings settings = TickSettings.Load(
            variable: Variables([]),
            baseDirectory: "/base",
            checkoutDirectory: "/checkout",
            env: EnvSettings.None,
            isExecutable: static path => StringComparer.Ordinal.Equals(x: path, y: INSTALLED)
        );

        Assert.Equal(expected: INSTALLED, actual: settings.OrchestratorCmd);
    }

    [Fact]
    public void TheEnvironmentOverridesTheDefaultsAndTheDerivedValuesFollow()
    {
        TickSettings settings = Load(
            variables:
            [
                ("XDG_PROJECTS_DIR", "/projects"),
                ("XDG_STATE_HOME", "/state"),
                ("XDG_CONFIG_HOME", "/config"),
                ("ORCHESTRATOR_CMD", "/opt/tool"),
                ("AGENT_TIMEOUT_MINUTES", "10"),
                ("MAX_CODE_REVIEW_ITERATIONS", "1"),
                ("MAX_SECURITY_REVIEW_ITERATIONS", "2"),
                ("MAX_COVERAGE_ITERATIONS", "3"),
                ("MAX_SIMPLIFY_ITERATIONS", "4"),
                ("GH_USER_RETRY_DELAY_SECS", "0"),
                ("PR_CREATOR_LOGIN", "app/helper[bot]"),
            ],
            env: EnvSettings.None
        );

        Assert.Equal(expected: "/projects", actual: settings.Work);
        Assert.Equal(expected: "/state/orchestrator", actual: settings.OrchestratorStateDir);
        Assert.Equal(expected: "/config", actual: settings.ConfigDirectory);
        Assert.Equal(expected: "/opt/tool", actual: settings.OrchestratorCmd);
        Assert.Equal(expected: "600", actual: settings.AgentTimeoutSecs);
        Assert.Equal(expected: "300", actual: settings.CodegraphInitTimeoutSecs);
        Assert.Equal(expected: "21", actual: settings.MaxPrTotalInvocations);
        Assert.Equal(expected: "0", actual: settings.GhUserRetryDelaySecs);
        Assert.Equal(expected: "app/helper[bot]", actual: settings.PrCreatorLogin);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1234567")]
    public static void ABudgetThatIsNotOneToSixDigitsFallsBackToItsDefault(string value)
    {
        TickSettings settings = Load(variables: [("MAX_CODE_REVIEW_ITERATIONS", value)], env: EnvSettings.None);

        Assert.Equal(expected: "15", actual: settings.MaxCodeReviewIterations);
        Assert.Equal(expected: "57", actual: settings.MaxPrTotalInvocations);
    }

    [Theory]
    [InlineData("MAX_PR_TOTAL_INVOCATIONS", "12345678", "57")]
    [InlineData("MAX_PR_TOTAL_INVOCATIONS", "1234567", "1234567")]
    [InlineData("AGENT_TIMEOUT_MINUTES", "soon", "5400")]
    [InlineData("GH_USER_RETRY_DELAY_SECS", "-1", "2")]
    [InlineData("PR_CREATOR_LOGIN", "not a login", "prpixie")]
    public static void AnInvalidOverrideFallsBack(string name, string value, string expected)
    {
        TickSettings settings = Load(variables: [(name, value)], env: EnvSettings.None);

        string actual = name switch
        {
            "MAX_PR_TOTAL_INVOCATIONS" => settings.MaxPrTotalInvocations,
            "AGENT_TIMEOUT_MINUTES" => settings.AgentTimeoutSecs,
            "GH_USER_RETRY_DELAY_SECS" => settings.GhUserRetryDelaySecs,
            _ => settings.PrCreatorLogin,
        };

        Assert.Equal(expected: expected, actual: actual);
    }

    [Fact]
    public void TheEnvFileSetsItsSettingsAndEmptiesTheRest()
    {
        EnvSettings env = new(
            WebhookUrl: ReadOnlyMemory<byte>.Empty,
            Exports: [],
            Sets: [Entry(name: "GIT_USER_NAME", value: "Someone"), Entry(name: "TRUSTED_APPS", value: "a, b")]
        );

        TickSettings settings = Load(variables: [("GIT_USER_EMAIL", "from-environment")], env: env);

        Assert.Equal(expected: "Someone", actual: settings.GitUserName);
        Assert.Equal(expected: "a, b", actual: settings.TrustedApps);
        Assert.Equal(expected: "", actual: settings.GitUserEmail);
    }

    [Fact]
    public void AnEnvironmentValueIsKeptUnlessTheEnvFileSetsIt()
    {
        EnvSettings env = new(
            WebhookUrl: ReadOnlyMemory<byte>.Empty,
            Exports: [],
            Sets: [Entry(name: "ORCHESTRATOR_SKIP_REPOS", value: "acme/skipped")]
        );

        TickSettings settings = Load(
            variables: [("CI_CHECK_TIMEOUT_MINUTES", "30"), ("ORCHESTRATOR_SKIP_REPOS", "acme/other")],
            env: env
        );

        Assert.Equal(expected: "30", actual: settings.CiCheckTimeoutMinutes);
        Assert.Equal(expected: "acme/skipped", actual: settings.OrchestratorSkipRepos);
    }

    [Fact]
    public void TheLastGitHubExportWinsOverTheEnvironment()
    {
        EnvSettings env = new(
            WebhookUrl: ReadOnlyMemory<byte>.Empty,
            Exports: [Entry(name: "GH_TOKEN", value: "first"), Entry(name: "GH_TOKEN", value: "second")],
            Sets: []
        );

        TickSettings settings = Load(variables: [("GH_TOKEN", "environment"), ("GH_HOST", "example.com")], env: env);

        Assert.Equal(expected: "second", actual: settings.GhToken);
        Assert.Equal(expected: "example.com", actual: settings.GhHost);
        Assert.Equal(expected: "", actual: settings.GhEnterpriseToken);
    }

    [Fact]
    public void TheTrustedAppsAreTheBuiltInsAndTheSettingWithoutTheCreator()
    {
        TickSettings settings = new() { TrustedApps = " zeta ,prpixie,, alpha", PrCreatorLogin = "prpixie" };

        Assert.Equal(
            expected: "[\"alpha\",\"copilot-pull-request-reviewer\",\"github-advanced-security[bot]\",\"zeta\"]",
            actual: TickLoop.TrustedAppsJson(settings)
        );
    }

    private static TickSettings Load(IReadOnlyList<(string Name, string Value)> variables, EnvSettings env)
    {
        return TickSettings.Load(
            variable: Variables(variables),
            baseDirectory: "/base",
            checkoutDirectory: "/checkout",
            env: env,
            isExecutable: static _ => false
        );
    }

    private static Func<string, string?> Variables(IReadOnlyList<(string Name, string Value)> variables)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal) { ["HOME"] = "/h" };

        foreach ((string name, string value) in variables)
        {
            map[name] = value;
        }

        return name => map.GetValueOrDefault(name);
    }

    private static EnvExport Entry(string name, string value)
    {
        return new(Name: name, Value: Encoding.UTF8.GetBytes(value));
    }
}
