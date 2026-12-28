using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

[DebuggerDisplay("TickCounters")]
public sealed class TickCounters
{
    public int Blocked { get; set; }
    public int Unchanged { get; set; }
    public int ActiveRepo { get; set; }
    public int NotOpen { get; set; }
    public int Error { get; set; }
    public int InfraFailure { get; set; }
    public int HumanDriven { get; set; }
}
