using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One work item's values in the tick's loop (slice 128 of 128 of #252): main's loop-body locals, lib/github's
// _PR_FIELDS and _ISSUE_FIELDS for the item, and the Work block's locals, all empty at the start of each item
[DebuggerDisplay("{Type} #{Id} in {Repo}")]
public sealed class TickItem
{
    public TickItem(string id, string type, string repo, string priority)
    {
        this.Id = id;
        this.Type = type;
        this.Repo = repo;
        this.Priority = priority;
    }

    public string Id { get; set; }

    public string Type { get; set; }

    public string Repo { get; }

    public string Priority { get; }

    public TickRepository? Repository { get; set; }

    public bool RepoActiveBefore { get; set; }

    public string OriginalIssueId { get; set; } = "";

    public string OpenPr { get; set; } = "";

    public string PrIdleAdvance { get; set; } = "0";

    public string IssueIdleAdvance { get; set; } = "0";

    public string PrNextPhase { get; set; } = "";

    public string PrRequiredChecks { get; set; } = "";

    public string PrBaseRequiresChecks { get; set; } = "";

    public string PlanApprovedOrLater { get; set; } = "";

    public string PrJson { get; set; } = "";

    public string PrReviewComments { get; set; } = "";

    public string PrIssueComments { get; set; } = "";

    public string PrHasUnaddressedComment { get; set; } = "";

    public string PrMergeState { get; set; } = "";

    public string TrustedLogins { get; set; } = "";

    // _PR_FIELDS: state, draft, merge-state, head-branch, title, head-sha, cross-repository, comments,
    // dependency-branch, dependency-label (and a field the read added after them)
    public IReadOnlyList<string> PrFields { get; set; } = [];

    // _PR_FIELDS_ROUTING and _PR_FIELDS_LABELS
    public IReadOnlyList<string> PrRouting { get; set; } = [];

    public IReadOnlyList<string> PrLabels { get; set; } = [];

    // _ISSUE_FIELDS: state and title
    public IReadOnlyList<string> IssueFields { get; set; } = [];

    // The Work block's locals
    public string MergeState { get; set; } = "";

    public string BranchName { get; set; } = "";

    public string DirtyBranch { get; set; } = "";

    public string ItemBranch { get; set; } = "";

    public string ItemHeadSha { get; set; } = "";

    public string AiInstructions { get; set; } = "";

    public string ContainerAiInstructions { get; set; } = "";

    public string BackgroundStall { get; set; } = "";

    public string PrFirstTouch { get; set; } = "false";

    public string PrecheckSection { get; set; } = "";

    public string PrecheckSessionLog { get; set; } = "";

    public string Prompt { get; set; } = "";

    public string ClaudeMd { get; set; } = "";

    // pr_field <name>: empty when no read filled it
    public string PrField(int index)
    {
        return this.PrFields.Count > index ? this.PrFields[index] : "";
    }

    // issue_field <name>: empty when no read filled it
    public string IssueField(int index)
    {
        return this.IssueFields.Count > index ? this.IssueFields[index] : "";
    }
}
