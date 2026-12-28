using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The options of run that take no value, as RunCommandParser read them: --start-up, --child and --loop
[DebuggerDisplay("Loop={Loop}")]
internal sealed class RunFlags
{
    public bool StartUp { get; set; }

    public bool Child { get; set; }

    public bool Loop { get; set; }
}
