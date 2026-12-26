namespace Credfeto.Orchestrator.Run;

// The child shell's values RestBlockingLimits holds, from the request (slice 124 of ~128 of #252)
internal sealed partial class RestRun
{
    // MAX_PR_TOTAL_INVOCATIONS, the round caps and REPO_WORK_DIR as the child sent them
    public RestBlockingLimits RequireLimits()
    {
        return new(
            MaxTotal: this.Request.MaxTotalInvocations,
            SimplifyCap: this.Request.SimplifyCap,
            ReviewCap: this.Request.ReviewCap,
            SecurityCap: this.Request.SecurityCap,
            CoverageCap: this.Request.CoverageCap,
            WorkDirectory: this.Request.WorkDirectory
        );
    }
}
