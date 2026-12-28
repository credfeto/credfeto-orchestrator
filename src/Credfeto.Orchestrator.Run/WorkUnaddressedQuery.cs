using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// pr_json_unaddressed_trusted_comments_text's predicate (slice 127 of 128 of #252): the pull request JSON, the trusted
// logins, both comment lists, the login left out, when the agent last read the pull request and each comment's cap
[DebuggerDisplay("LastSeen={LastSeen}")]
public sealed record WorkUnaddressedQuery(
    string PullRequestJson,
    string TrustedLogins,
    string ReviewComments,
    string IssueComments,
    string ExcludeLogin,
    string LastSeen,
    string PerCommentMax
);
