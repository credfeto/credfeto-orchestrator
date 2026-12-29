using System;
using System.Collections.Generic;
using Credfeto.Orchestrator.GitHub.Api;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// Where the tool's github-api sends its calls and the token it sends, as gh chose them (#2348)
public sealed class GitHubApiSettingsLoaderTests : TestBase
{
    [Theory]
    [InlineData(null)]
    [InlineData("github.com")]
    [InlineData("API.github.com")]
    public static void GitHubComIsTheApiHostWithGhToken(string? host)
    {
        GitHubApiSettings settings = Load(("GH_HOST", host), ("GH_TOKEN", "t1"), ("GH_ENTERPRISE_TOKEN", "e1"));

        Assert.Equal(expected: new Uri("https://api.github.com/"), actual: settings.Rest);
        Assert.Equal(expected: new Uri("https://api.github.com/graphql"), actual: settings.GraphQl);
        Assert.Equal(expected: "t1", actual: settings.Token);
    }

    [Fact]
    public static void GitHubTokenIsTheFallback()
    {
        Assert.Equal(expected: "t2", actual: Load(("GITHUB_TOKEN", "t2")).Token);
    }

    // The hosts' proxy: an Enterprise-style host with the enterprise token
    [Fact]
    public static void AnotherHostIsEnterpriseStyle()
    {
        GitHubApiSettings settings = Load(
            ("GH_HOST", "github-api.example.test"),
            ("GH_TOKEN", "t1"),
            ("GITHUB_ENTERPRISE_TOKEN", "e2")
        );

        Assert.Equal(expected: new Uri("https://github-api.example.test/api/v3/"), actual: settings.Rest);
        Assert.Equal(expected: new Uri("https://github-api.example.test/api/graphql"), actual: settings.GraphQl);
        Assert.Equal(expected: "e2", actual: settings.Token);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080/github/", "http://127.0.0.1:8080/github/")]
    [InlineData("https://api.example.test", "https://api.example.test/")]
    public static void TheTestOverrideReplacesTheHost(string url, string rest)
    {
        GitHubApiSettings settings = Load(("ORCHESTRATOR_GITHUB_API_URL", url), ("GH_TOKEN", "t1"));

        Assert.Equal(expected: new Uri(rest), actual: settings.Rest);
        Assert.Equal(expected: new Uri(rest + "graphql"), actual: settings.GraphQl);
    }

    [Theory]
    [InlineData("http://api.example.test")]
    [InlineData("ftp://127.0.0.1/")]
    [InlineData("not a url")]
    public static void AnOverrideThatIsNotHttpsOrLoopbackIsRefused(string url)
    {
        GitHubApiException exception = Assert.Throws<GitHubApiException>(() =>
            Load(("ORCHESTRATOR_GITHUB_API_URL", url), ("GH_TOKEN", "t1"))
        );

        Assert.DoesNotContain(expectedSubstring: url, actualString: exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("bad token\r\nX-Other: 1")]
    public static void AMissingOrUnsafeTokenIsRefused(string? token)
    {
        GitHubApiException exception = Assert.Throws<GitHubApiException>(() => Load(("GH_TOKEN", token)));

        Assert.DoesNotContain(
            expectedSubstring: "bad token",
            actualString: exception.Message,
            StringComparison.Ordinal
        );
    }

    // No variable: the token gh auth login stored for the host, as gh falls back to it
    [Theory]
    [InlineData(null, "gho_com")]
    [InlineData("github-api.example.test", "gho_proxy")]
    public static void WithoutATokenVariableGhsHostsFileGivesIt(string? host, string expected)
    {
        const string hosts =
            "github.com:\n    user: bot\n    oauth_token: gho_com\n    users:\n        other:\n"
            + "            oauth_token: gho_other\ngithub-api.example.test:\n    oauth_token: \"gho_proxy\"\n";

        GitHubApiSettings settings = LoadWithHosts(hosts, ("GH_HOST", host), ("HOME", "/home/u"));

        Assert.Equal(expected: expected, actual: settings.Token);
    }

    [Fact]
    public static void AnAccountsTokenIsNotTheHostsToken()
    {
        const string hosts = "github.com:\n    users:\n        other:\n            oauth_token: gho_other\n";

        Assert.Throws<GitHubApiException>(() => LoadWithHosts(hosts, ("HOME", "/home/u")));
    }

    [Theory]
    [InlineData("/c", null, "/c/hosts.yml")]
    [InlineData(null, "/x", "/x/gh/hosts.yml")]
    [InlineData(null, null, "/home/u/.config/gh/hosts.yml")]
    public static void HostsYmlIsWhereGhKeepsIt(string? configDirectory, string? xdg, string expected)
    {
        Dictionary<string, string?> values = new(StringComparer.Ordinal)
        {
            ["GH_CONFIG_DIR"] = configDirectory,
            ["XDG_CONFIG_HOME"] = xdg,
            ["HOME"] = "/home/u",
        };

        Assert.Equal(expected: expected, actual: GhHostsFile.Path(name => values.GetValueOrDefault(name)));
    }

    private static GitHubApiSettings Load(params (string Name, string? Value)[] variables)
    {
        Dictionary<string, string?> values = [with(StringComparer.Ordinal)];

        foreach ((string name, string? value) in variables)
        {
            values[name] = value;
        }

        return GitHubApiSettingsLoader.Load(
            environment: name => values.GetValueOrDefault(name),
            readFile: static _ => null
        );
    }

    private static GitHubApiSettings LoadWithHosts(string hosts, params (string Name, string? Value)[] variables)
    {
        Dictionary<string, string?> values = [with(StringComparer.Ordinal)];

        foreach ((string name, string? value) in variables)
        {
            values[name] = value;
        }

        return GitHubApiSettingsLoader.Load(
            environment: name => values.GetValueOrDefault(name),
            readFile: path => StringComparer.Ordinal.Equals(x: path, y: "/home/u/.config/gh/hosts.yml") ? hosts : null
        );
    }
}
