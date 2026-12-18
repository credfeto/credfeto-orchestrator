using System.Diagnostics;
using Credfeto.Orchestrator.Discovery;

namespace Credfeto.Orchestrator.Commands;

// Endpoint is the priorities feed or the githubstatus.com summary; User is the login sent with the feed, or the login
// issue-fields answers the assignee question for (null for none);
// Retry is for the feed and the collaborators read; TrustedLogins is the trusted-logins request; Rules is for the
// GitHub health gate; Owner is the work list's --owner filter (null for none); SkipRepos is the item gates'
// --skip-repos value, ORCHESTRATOR_SKIP_REPOS as the shell holds it; StandOff is the stand-off candidates' Issue,
// logins and trusted logins (null for every other read); Repository is the queued items' --repo (empty for every other
// read); BoardId is the Workflow board reads' --option-id (board-approved-items) or --project-id (board-item-card,
// board-collaborator-invite), board-response-field's --field or board-setup-issue's --title, empty for every other
// read; BoardCount is board-collaborator-invite's --count (0 for every other read); PrStandOff is the pull request
// stand-off's logins, email and trusted users (null for every other read); PrCiGate is the pull request CI gate's
// state file, head commit and clock (null for every other read)
[DebuggerDisplay("Read={Read}, Endpoint={Endpoint}")]
public sealed record DiscoveryCommand(
    DiscoveryRead Read,
    string Endpoint,
    string? User,
    RetryPolicy Retry,
    TrustedLoginsRequest? TrustedLogins,
    GitHubHealthRules Rules,
    string? Owner = null,
    string SkipRepos = "",
    StandOffRequest? StandOff = null,
    string Repository = "",
    string BoardId = "",
    int BoardCount = 0,
    PrStandOffRequest? PrStandOff = null,
    PrCiGateRequest? PrCiGate = null
);
