using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run.Tests;

// The post-run fingerprints as a test sees them (slice 127 of 128 of #252): each names what it was given
internal sealed class FakeFingerprints : IFingerprintCalculator
{
    public string PullRequest(
        string pullRequestJson,
        string? trustedLoginsJson,
        string? reviewCommentsJson,
        int schemaVersion
    )
    {
        return "pr-fp " + pullRequestJson + " " + reviewCommentsJson;
    }

    public string Issue(string issueJson, string? trustedLoginsJson, string? planApproved, int schemaVersion)
    {
        return "issue-fp " + issueJson + " " + planApproved;
    }
}
