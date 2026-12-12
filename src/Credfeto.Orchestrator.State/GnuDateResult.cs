using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.State;

// What one run of date printed (null when it failed), whether mktime moved the result off the calendar's midnight
// (a midnight the zone skips), and whether the zone came from a zone file rather than a POSIX TZ string or UTC
[DebuggerDisplay("Printed={Printed}, Moved={Moved}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct GnuDateResult(string? Printed, bool Moved, bool ZoneFromFile);
