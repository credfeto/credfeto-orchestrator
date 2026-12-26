using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The options of run that take no value, as RunCommandParser read them: --start-up, --child, --loop, --pr-read,
// --pr-blocked, --pr-blocked-side, (slice 122 of ~128 of #252) --pr-blocked-notice, (slice 123 of ~132)
// --pr-standoff and (slice 124 of ~128) --pr-rest
[DebuggerDisplay("Loop={Loop}")]
internal sealed class RunFlags
{
    public bool StartUp { get; set; }

    public bool Child { get; set; }

    public bool Loop { get; set; }

    public bool PrRead { get; set; }

    public bool PrBlocked { get; set; }

    public bool PrBlockedSide { get; set; }

    public bool PrBlockedNotice { get; set; }

    public bool PrStandOff { get; set; }

    public bool PrRest { get; set; }

    public bool IssuePath { get; set; }
}
