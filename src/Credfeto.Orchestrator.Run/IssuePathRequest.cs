using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What oneshot sends for an Issue's path from its fingerprint on (slice 125 of 128 of #252): the item given last, its
// number and repository, the tool bash runs, the checkout and session directories, the locale bash's tool reads take,
// the fingerprint schema and idle budget, the GitHub login, the board's two answers (exactly Approved, and at or past
// it) and the trusted logins and Issue JSON bash read
[DebuggerDisplay("Issue={Number} Repository={Repository}")]
public sealed record IssuePathRequest(
    int Index,
    string Number,
    string Repository,
    string Command,
    string CheckoutDirectory,
    string SessionDirectory,
    string CharacterType,
    string Collation,
    int SchemaVersion,
    int MaxIdle,
    string Me,
    bool PlanApproved,
    bool PlanApprovedOrLater,
    string TrustedLogins,
    string IssueJson
);
