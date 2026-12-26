using System;
using System.ComponentModel;

namespace Credfeto.Orchestrator.Run;

// The rest of the pull-request path cannot go on exactly as bash would, and nothing that changes anything has run yet,
// so bash takes it (slice 124 of ~128 of #252, PullRequestRest)
[Description("The rest of the pull-request path cannot be run exactly as bash would")]
public sealed partial class RestRefusedException : Exception;
