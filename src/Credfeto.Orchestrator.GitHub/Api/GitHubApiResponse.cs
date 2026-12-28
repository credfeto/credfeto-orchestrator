using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub.Api;

// The HTTP status of a GitHub API call and the body it answered with
[DebuggerDisplay("Status={Status}")]
public readonly record struct GitHubApiResponse(int Status, ReadOnlyMemory<byte> Body)
{
    public bool IsSuccess => this.Status is >= 200 and < 300;
}
