using System;
using System.Buffers;
using System.Linq;

namespace Credfeto.Orchestrator.GitHub.Api;

// The host and token gh used, from the same variables oneshot exports from .env (lib/core): GH_HOST names the API
// host, and a host other than github.com is an Enterprise-style one (https://<host>/api/v3/ and /api/graphql) whose
// token is GH_ENTERPRISE_TOKEN (then GITHUB_ENTERPRISE_TOKEN); github.com is https://api.github.com with GH_TOKEN (then
// GITHUB_TOKEN). With no variable set, the token is the one gh auth login stored for the host in gh's hosts.yml
// (GhHostsFile), as gh falls back to it. ORCHESTRATOR_GITHUB_API_URL replaces the host for tests: https, or http to a
// loopback address only.
public static class GitHubApiSettingsLoader
{
    public const string OverrideVariable = "ORCHESTRATOR_GITHUB_API_URL";

    private const string GITHUB = "github.com";

    private static readonly string[] GitHubTokens = ["GH_TOKEN", "GITHUB_TOKEN"];

    private static readonly string[] EnterpriseTokens = ["GH_ENTERPRISE_TOKEN", "GITHUB_ENTERPRISE_TOKEN"];

    // RFC 6750's token68 characters, so a value can never smuggle in a second header
    private static readonly SearchValues<char> TokenCharacters = SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._~+/=-"
    );

    // readFile: a file's text, null when it cannot be read
    public static GitHubApiSettings Load(Func<string, string?> environment, Func<string, string?> readFile)
    {
        string? replaced = environment(OverrideVariable);

        if (!string.IsNullOrEmpty(replaced))
        {
            return Replaced(url: replaced, environment: environment);
        }

        string host = (environment("GH_HOST") ?? string.Empty).ToLowerInvariant();

        if (host.Length == 0 || StringComparer.Ordinal.Equals(x: host, y: GITHUB) || IsGitHubApi(host))
        {
            return new(
                rest: new("https://api.github.com/"),
                graphQl: new("https://api.github.com/graphql"),
                token: Token(environment: environment, variables: GitHubTokens)
                    ?? HostsToken(environment: environment, readFile: readFile, host: GITHUB)
                    ?? throw NoToken(GitHubTokens)
            );
        }

        if (Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            throw new GitHubApiException("GH_HOST is not a host name");
        }

        return new(
            rest: new("https://" + host + "/api/v3/"),
            graphQl: new("https://" + host + "/api/graphql"),
            token: Token(environment: environment, variables: EnterpriseTokens)
                ?? HostsToken(environment: environment, readFile: readFile, host: host)
                ?? throw NoToken(EnterpriseTokens)
        );
    }

    private static string? HostsToken(Func<string, string?> environment, Func<string, string?> readFile, string host)
    {
        string? path = GhHostsFile.Path(environment);
        string? text = path is null ? null : readFile(path);
        string? token = text is null ? null : GhHostsFile.Token(text: text, host: host);

        return token is null ? null : Checked(token);
    }

    private static bool IsGitHubApi(string host)
    {
        return StringComparer.Ordinal.Equals(x: host, y: "api." + GITHUB);
    }

    private static GitHubApiSettings Replaced(string url, Func<string, string?> environment)
    {
        if (
            !Uri.TryCreate(uriString: url.TrimEnd('/'), uriKind: UriKind.Absolute, result: out Uri? root)
            || !IsAllowed(root)
        )
        {
            // The value is not echoed: it is operator configuration, but it could hold credentials
            throw new GitHubApiException($"{OverrideVariable} is not an https URL or an http URL to this machine");
        }

        string text = root.AbsoluteUri.TrimEnd('/');

        return new(
            rest: new(text + "/"),
            graphQl: new(text + "/graphql"),
            token: Token(environment: environment, variables: [.. GitHubTokens, .. EnterpriseTokens])
                ?? throw NoToken([.. GitHubTokens, .. EnterpriseTokens])
        );
    }

    private static bool IsAllowed(Uri root)
    {
        return StringComparer.Ordinal.Equals(x: root.Scheme, y: Uri.UriSchemeHttps)
            || StringComparer.Ordinal.Equals(x: root.Scheme, y: Uri.UriSchemeHttp) && root.IsLoopback;
    }

    private static string? Token(Func<string, string?> environment, string[] variables)
    {
        string? token = variables.Select(environment).FirstOrDefault(static value => !string.IsNullOrEmpty(value));

        return token is null ? null : Checked(token);
    }

    private static string Checked(string token)
    {
        return token.AsSpan().ContainsAnyExcept(TokenCharacters)
            ? throw new GitHubApiException("the GitHub token holds characters a token header cannot contain")
            : token;
    }

    private static GitHubApiException NoToken(string[] variables)
    {
        return new(
            "no GitHub token: set " + string.Join(separator: " or ", value: variables) + " or run gh auth login"
        );
    }
}
