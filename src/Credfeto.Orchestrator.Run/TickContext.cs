using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What the tick's loop works with (slice 128 of 128 of #252): the settings, the run-wide state, the owner main was
// given (empty for none) and the process environment's variables (LC_ALL, LC_CTYPE, LANG, HOME, XDG_RUNTIME_DIR and
// SSH_AUTH_SOCK, as bash passed them on)
[DebuggerDisplay("Owner={Owner}")]
public sealed record TickContext(TickSettings Settings, TickRunState Run, string Owner, Func<string, string?> Variable);
