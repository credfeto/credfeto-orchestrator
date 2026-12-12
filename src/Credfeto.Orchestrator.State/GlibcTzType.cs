using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.State;

// A zone file's local time type (glibc's struct ttinfo): its offset east of UTC, whether it is DST (0 or 1), and
// whether the transitions to it are given in standard time (IsStd) or UTC (IsGmt)
[DebuggerDisplay("Offset={Offset}, IsDst={IsDst}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct GlibcTzType(int Offset, byte IsDst, bool IsStd, bool IsGmt);
