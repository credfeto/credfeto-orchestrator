using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman.Tests;

// One case of test/fixtures/podman-run-parity.json: Arguments are podman's arguments as bash gives them (the run
// arguments, the image and the command's arguments, each decoded from printf %b text, so they may not be UTF-8),
// LoggedArguments how many of them a dry run shows; the stand-in prints PodmanStdout and PodmanStderr, does
// PodmanBehaviour and exits PodmanStatus; Status, Stdout, Stderr (printf %b text; with SameFile the one file is in
// Stdout), ArgvSha256 and Stdin are what bash's run returned and left
[DebuggerDisplay("Name={Name}, Tool={Tool}, Status={Status}")]
internal sealed record PodmanRunParityCase(
    string Name,
    string Tool,
    string Timeout,
    string KillAfter,
    bool SameFile,
    IReadOnlyList<byte[]> Arguments,
    int LoggedArguments,
    string PodmanStdout,
    string PodmanStderr,
    int PodmanStatus,
    string PodmanBehaviour,
    bool TimeoutDependent,
    string DryRun,
    int Status,
    string Stdout,
    string Stderr,
    string ArgvSha256,
    string Stdin
);
