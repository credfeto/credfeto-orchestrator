namespace Credfeto.Orchestrator.Run;

// Where the reads of the rest of the pull-request path end in bash other than by die (slice 124 of ~128 of #252,
// RestReadsBehind): the reason in the run's died answer
internal static class RestReadsDeaths
{
    // $(( (current_time - saved_timestamp) / 60 )) in pr_unknown_merge_state_recheck_due failed (an 8 or 9 after a
    // leading 0, or digits other than ASCII ones): bash prints its arithmetic error and oneshot's whole main ends
    public const string ARITHMETIC = "merge-state-arithmetic";
}
