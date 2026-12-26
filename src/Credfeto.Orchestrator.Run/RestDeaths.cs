namespace Credfeto.Orchestrator.Run;

// Why bash would die on the rest of the pull-request path (slice 124 of ~128 of #252, RestDiedException): the reason
// in the run's died answer, from which the child gives bash's own die message
internal static class RestDeaths
{
    // "Failed to compute fingerprint for PR #<number> in <repository>"
    public const string FINGERPRINT = "fingerprint";

    // "Failed to create session directory: <SESSION_BASE_DIR>"
    public const string SESSION_DIRECTORY = "session-dir";

    // "Failed to write merge state file: <file>"
    public const string MERGE_STATE_FILE = "merge-state-file";

    // "Failed to write CI state file: <file>"
    public const string CI_STATE_FILE = "ci-state-file";
}
