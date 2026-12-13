using System;
using System.ComponentModel;

namespace Credfeto.Orchestrator.State;

// A step of the shell commands a write replaces failed as that command would have, and left the files as it would
// have: the message holds one line per failed step
[Description("A step of the state write failed as the shell command would have")]
public sealed partial class StateStepFailedException : Exception;
