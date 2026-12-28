using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// An Issue's path from its fingerprint on (slices 125 and 126 of 128 of #252), as the entry (IssuePath.Entry, slice 127)
// hands it over once it has read the Issue: its number and repository, the tool bash runs, the checkout and session
// directories, the locale bash's tool reads take, the fingerprint schema and the idle and total budgets, the GitHub
// login, the board's two answers (exactly Approved, and at or past it) and whether the repository has a Workflow board,
// the trusted logins and the trusted people among them, the cfwf MCP URL, the pull request creator's login, the bot's
// commit email, the commit-author read's retries and delay, and the Issue JSON read
[DebuggerDisplay("Issue={Number} Repository={Repository}")]
public sealed record IssuePathRequest(
    string Number,
    string Repository,
    string Command,
    string CheckoutDirectory,
    string SessionDirectory,
    string CharacterType,
    string Collation,
    int SchemaVersion,
    int MaxIdle,
    int MaxTotal,
    string Me,
    bool PlanApproved,
    bool PlanApprovedOrLater,
    bool HasBoard,
    string TrustedLogins,
    string TrustedUsers,
    string McpEndpoint,
    string Creator,
    string GitEmail,
    int FetchAttempts,
    int FetchDelaySeconds,
    string IssueJson
);
