namespace Credfeto.Orchestrator.Run.Tests;

// The entry requests the Issue entry tests share: Issue 7 of acme/r1 on a board whose options are o1 (Not Started) to
// o4 (Development), the listing not fetched in the shell and nothing cached
internal static class IssueEntries
{
    public const string TRUSTED = """["owner","helper-app"]""";

    public static IssueEntryRequest Request()
    {
        IssuePathRequest path = IssuePaths.Request(json: string.Empty, approved: false, orLater: false) with
        {
            TrustedLogins = string.Empty,
            TrustedUsers = string.Empty,
        };

        return new(
            Path: path,
            Owner: "acme",
            Whitelist: string.Empty,
            TrustedApps: string.Empty,
            CollaboratorAttempts: 3,
            CollaboratorDelaySeconds: 0,
            CachedTrustedLogins: string.Empty,
            TrustedAppsJson: """["helper-app"]""",
            ProjectId: "P1",
            ListingFetched: false,
            CachedOptionId: string.Empty,
            CachedPresence: string.Empty,
            Options: [("Not Started", "o1"), ("Planning", "o2"), ("Approved", "o3"), ("Development", "o4")]
        );
    }

    // The fingerprint the Issue path computes for json once the entry has read it with these board answers
    public static string Fingerprint(string json, bool approved)
    {
        IssuePathRequest request = IssuePaths.Request(json: json, approved: approved, orLater: false) with
        {
            TrustedLogins = TRUSTED,
        };

        return IssuePaths.Fingerprint(request);
    }
}
