using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What main's locals and bash's per-tick caches hold as the rest of the pull-request path runs (slice 124 of ~128 of
// #252, RestRun), handed back to the child after the answer (PullRequestRest): every value as bash would hold it,
// bytes; true and false as the strings bash keeps
[DebuggerDisplay("MergeState={MergeState}")]
internal sealed class RestState
{
    public RestState(PullRequestRestRequest request, byte[] json)
    {
        this.Json = json;
        this.AutoMergeAllowed = request.AutoMergeAllowed.ToArray();
        this.ListingFetched = request.Fetched.Span.SequenceEqual("1"u8);
        this.ItemOptionId = request.CachedOptionId.ToArray();
        this.ItemPresence = request.CachedPresence.ToArray();
    }

    // main's pr_json
    public byte[] Json { get; set; }

    public byte[] ReviewComments { get; set; } = [];

    public byte[] IssueComments { get; set; } = [];

    public byte[] RequiredChecks { get; set; } = [];

    public byte[] BaseRequiresChecks { get; set; } = [];

    public byte[] LookupFailed { get; set; } = "false"u8.ToArray();

    // pr_fp and saved_fp
    public byte[] Fingerprint { get; set; } = [];

    public byte[] SavedFingerprint { get; set; } = [];

    public byte[] Draft { get; set; } = [];

    public byte[] MergeState { get; set; } = [];

    public byte[] Unaddressed { get; set; } = "false"u8.ToArray();

    public byte[] PipelineFinished { get; set; } = [];

    // pr_idle_advance: "0", as main resets it for each item, or "1"
    public byte[] IdleAdvance { get; set; } = "0"u8.ToArray();

    public byte[] NextPhase { get; set; } = [];

    // PR_INVOCATION_TOTAL and PR_INVOCATION_IDLE, once a load set them (null: bash's own values stand)
    public byte[]? InvocationTotal { get; set; }

    public byte[]? InvocationIdle { get; set; }

    // _REPO_AUTO_MERGE_ALLOWED[item_repo]
    public byte[] AutoMergeAllowed { get; set; }

    // The board listing as the child shell holds it: _WF_ITEM_STATUS_FETCHED[REPO_FULL], the entries a fetch outside a
    // command substitution added to _WF_ITEM_STATUS_OPTION_ID (key and option id, in the order they were set), and this
    // item's option id and card presence as the shell holds them
    public bool ListingFetched { get; set; }

    public List<(byte[] Key, byte[] OptionId)> ListingEntries { get; } = [];

    public byte[] ItemOptionId { get; set; }

    public byte[] ItemPresence { get; set; }
}
