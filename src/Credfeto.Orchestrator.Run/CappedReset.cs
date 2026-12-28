namespace Credfeto.Orchestrator.Run;

// What reset_issue_invocation_counts_if_capped found for an Issue not carrying Blocked (slice 127 of 128 of #252): no
// runaway-blocked marker, or its budget reset (None); Blocked still on it in a live read (Blocked); the marker that
// could not be read or removed (Unknown); or the reset counters that could not be written (Died, as bash died)
public enum CappedReset
{
    None,
    Blocked,
    Unknown,
    Died,
}
