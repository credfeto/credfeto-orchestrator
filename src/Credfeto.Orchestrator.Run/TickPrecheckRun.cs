using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One pre-check of TickItemChecks: the item and the SHA under its cache key, and what ensure_precheck_result set
// (PRECHECK_STATUS, PRECHECK_ERROR, PRECHECK_RESTORE_FAILED)
[DebuggerDisplay("Key={Key}, Sha={Sha}, Status={Status}")]
internal sealed class TickPrecheckRun
{
    public TickPrecheckRun(TickRepository repository, string key, string sha, string itemType, string itemId)
    {
        this.Repository = repository;
        this.Key = key;
        this.Sha = sha;
        this.ItemType = itemType;
        this.ItemId = itemId;
    }

    public TickRepository Repository { get; }

    public string Key { get; }

    public string Sha { get; }

    public string ItemType { get; }

    public string ItemId { get; }

    public string Status { get; set; } = string.Empty;

    public string Error { get; set; } = string.Empty;

    public bool RestoreFailed { get; set; }

    public void Fail(string error)
    {
        this.Status = "error";
        this.Error = error;
    }
}
