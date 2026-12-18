using System.Diagnostics;

namespace Credfeto.Orchestrator.Commands;

// discovery pr-ci-gate's options: the pull request's CI-pending state file (--state-file, pr_head_oid_file_path), its
// head commit as pr_field head-sha read it (--head-sha, empty when the shell has none), the time in seconds since the
// epoch (--now) and CI_CHECK_TIMEOUT_MINUTES (--timeout-minutes)
[DebuggerDisplay("StateFile={StateFile}, HeadSha={HeadSha}, Now={Now}")]
public sealed record PrCiGateRequest(string StateFile, string HeadSha, long Now, long TimeoutMinutes);
