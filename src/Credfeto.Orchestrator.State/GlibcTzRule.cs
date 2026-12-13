using System.Diagnostics;

namespace Credfeto.Orchestrator.State;

// glibc's tz_rule (time/tzset.c): one half of a POSIX TZ string, its offset east of UTC and when its time starts: a
// Julian day without (J1, Jn) or with (J0, n) the leap day, or the nth (N) weekday (D) of month M, at Seconds local
// time. Change caches the start for ComputedFor, as compute_change does.
[DebuggerDisplay("Type={Type}, M={Month}, N={Week}, D={Day}, Secs={Seconds}, Offset={Offset}")]
public sealed class GlibcTzRule
{
    public GlibcTzRuleType Type { get; set; }

    public ushort Month { get; set; }

    public ushort Week { get; set; }

    public ushort Day { get; set; }

    public int Seconds { get; set; }

    public int Offset { get; set; }

    public long Change { get; set; }

    public int ComputedFor { get; set; }
}
