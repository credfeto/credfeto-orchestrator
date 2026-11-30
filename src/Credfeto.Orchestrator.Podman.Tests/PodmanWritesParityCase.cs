using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman.Tests;

// One case of test/fixtures/podman-writes-parity.json: Argument, Stdout, Stderr and each response's arguments and
// output are printf %b text; Calls holds each podman call bash made, its arguments joined and ended by \x1f; DryRun is
// the line the tool logs for a case it answers when asked with --dry-run
[DebuggerDisplay("Function={Function}, Mode={Mode}, Tool={Tool}, Status={Status}")]
public sealed record PodmanWritesParityCase(
    string Function,
    string Argument,
    string Mode,
    string Tool,
    string DryRun,
    IReadOnlyList<PodmanParityResponse> Responses,
    string Stdout,
    string Stderr,
    int Status,
    IReadOnlyList<string> Calls
);
