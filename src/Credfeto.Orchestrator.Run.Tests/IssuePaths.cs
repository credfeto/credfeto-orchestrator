using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run.Tests;

// The Issues and requests the Issue path tests share
internal static class IssuePaths
{
    public const string NO_PLAN =
        """{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}""";

    public const string WITH_PLAN =
        """{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[{"author":{"login":"bot"},"authorAssociation":"NONE","body":"## Implementation Plan\nsteps"}],"assignees":[],"milestone":null}""";

    // The plan followed by the repository owner's sign-off
    public const string WITH_SIGNED_OFF_PLAN =
        """{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[{"author":{"login":"bot"},"authorAssociation":"NONE","body":"## Implementation Plan\nsteps"},{"author":{"login":"owner"},"authorAssociation":"OWNER","body":"lgtm"}],"assignees":[],"milestone":null}""";

    private static readonly FingerprintCalculator Fingerprints = new();

    public static IssuePath Path(IIssuePathTools tools)
    {
        return new(tools: tools, fingerprints: Fingerprints);
    }

    public static string Fingerprint(IssuePathRequest request)
    {
        return Fingerprints.Issue(
            issueJson: request.IssueJson,
            trustedLoginsJson: request.TrustedLogins,
            planApproved: request.PlanApproved ? "true" : "false",
            schemaVersion: request.SchemaVersion
        );
    }

    public static IssuePathRequest Request(string json, bool approved, bool orLater)
    {
        return new(
            Number: "7",
            Repository: "acme/r1",
            Command: "/opt/tool",
            CheckoutDirectory: "/w",
            SessionDirectory: "/s",
            CharacterType: "C.UTF-8",
            Collation: "C.UTF-8",
            SchemaVersion: 3,
            MaxIdle: 3,
            MaxTotal: 10,
            Me: "bot",
            PlanApproved: approved,
            PlanApprovedOrLater: orLater,
            HasBoard: true,
            TrustedLogins: """["owner","helper-app"]""",
            TrustedUsers: """["owner"]""",
            McpEndpoint: "https://mcp.example/mcp",
            Creator: "creator-bot",
            GitEmail: "bot@example.com",
            FetchAttempts: 2,
            FetchDelaySeconds: 0,
            IssueJson: json
        );
    }
}
