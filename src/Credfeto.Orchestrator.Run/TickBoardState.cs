using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

[DebuggerDisplay("TickBoardState")]
public sealed class TickBoardState
{
    public string ProjectId { get; set; } = "";
    public string StatusFieldId { get; set; } = "";
    public Dictionary<string, string> OptionIds { get; } = [with(System.StringComparer.Ordinal)];
    public string CachedRepo { get; set; } = "";
    public bool CreationFailed { get; set; }
    public bool ConversionFailed { get; set; }
    public Dictionary<string, string> ItemStatusFetched { get; } = [with(System.StringComparer.Ordinal)];
    public Dictionary<string, string> ItemStatusOptionId { get; } = [with(System.StringComparer.Ordinal)];
    public Dictionary<string, string> ItemBoardPresence { get; } = [with(System.StringComparer.Ordinal)];
    public Dictionary<string, string> RepoAutoMergeAllowed { get; } = [with(System.StringComparer.Ordinal)];
}
