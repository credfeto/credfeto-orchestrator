using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub.Api;

// Where the GitHub API calls go and the token they send. Not a record: a record's generated ToString would print the
// token
[DebuggerDisplay("Rest={Rest}, GraphQl={GraphQl}")]
public sealed class GitHubApiSettings
{
    public GitHubApiSettings(Uri rest, Uri graphQl, string token)
    {
        this.Rest = rest;
        this.GraphQl = graphQl;
        this.Token = token;
    }

    // The REST API's root, ending in a "/"
    public Uri Rest { get; }

    public Uri GraphQl { get; }

    public string Token { get; }
}
