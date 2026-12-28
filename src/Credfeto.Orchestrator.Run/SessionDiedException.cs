using System;
using System.ComponentModel;

namespace Credfeto.Orchestrator.Run;

// Bash would die here (slice 127 of 128 of #252, Session): the message is die's; the notice oneshot sends first is
// already in the answer
[Description("bash would die in the session")]
public sealed partial class SessionDiedException : Exception;
