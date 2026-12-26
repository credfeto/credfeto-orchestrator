using System;
using System.ComponentModel;

namespace Credfeto.Orchestrator.Run;

// Bash would die here (slice 124 of ~128 of #252, PullRequestRest): the message names the reason bash's die gives
// (fingerprint, session-dir, merge-state-file or ci-state-file)
[Description("bash would die on the rest of the pull-request path")]
public sealed partial class RestDiedException : Exception;
