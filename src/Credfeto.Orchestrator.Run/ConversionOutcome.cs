using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What project_status_convert left: the converted Status field's JSON (PROJECT_STATUS_FIELD), or null with the step
// that failed (PROJECT_STATUS_FAILED_STEP)
[DebuggerDisplay("FailedStep={FailedStep}")]
internal sealed record ConversionOutcome(string? Field, string FailedStep);
