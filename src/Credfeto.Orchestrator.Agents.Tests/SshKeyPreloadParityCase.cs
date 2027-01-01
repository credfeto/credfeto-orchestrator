using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Agents.Tests;

// One case of the preload fixture: the home directory, the files under its .ssh, the provider ssh-add had (null when
// SSH_SK_PROVIDER was unset), the reply the agent gave every request, ssh-add's exit status, the requests it sent (hex,
// without their lengths) and the seconds the run started and ended in
[DebuggerDisplay("Status={Status}, Requests={Requests.Count}")]
internal sealed record SshKeyPreloadParityCase(
    string Home,
    IReadOnlyList<SshKeyPreloadParityFile> Files,
    string? Provider,
    byte[] Reply,
    int Status,
    IReadOnlyList<string> Requests,
    long Before,
    long After
);
