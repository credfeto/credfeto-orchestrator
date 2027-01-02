using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub.Api;

// One parsed github-api call. PullRequest says the item is a pull request (pr) rather than an Issue (issue); Number
// is the item's number or the invitation's id; Text is the label, the label to create, the search, the issue title or
// the board state to set; Jq the --jq program (empty for none); Fields the --json fields
[DebuggerDisplay("{Operation} {Repository} {Number}")]
public sealed record GitHubApiCommand(GitHubApiOperation Operation)
{
    public bool PullRequest { get; init; }

    public string Number { get; init; } = string.Empty;

    public string Repository { get; init; } = string.Empty;

    public string Text { get; init; } = string.Empty;

    public string Fields { get; init; } = string.Empty;

    public string Jq { get; init; } = string.Empty;

    public string Body { get; init; } = string.Empty;

    public string Color { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Head { get; init; } = string.Empty;

    public string Owner { get; init; } = string.Empty;

    public string Login { get; init; } = string.Empty;

    public string Priority { get; init; } = string.Empty;

    public int Limit { get; init; }

    public IReadOnlyList<string> Labels { get; init; } = [];
}
