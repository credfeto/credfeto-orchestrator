using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

[DebuggerDisplay("TickPrecheck")]
public sealed record TickPrecheck(string Section, string SessionLog, bool RestoreFailed);
