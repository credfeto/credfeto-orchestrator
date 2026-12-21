using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// How the GitHub steps after the run lock ended (GitHubSteps, slice 115 of ~122): StopStatus the status the run
// ends with when the health gate stopped it (0 for a skipped tick, 1 when it died), null when they carried on; Login
// then the GitHub login they resolved, empty when they could not
[DebuggerDisplay("StopStatus={StopStatus}")]
public sealed record GitHubOutcome(int? StopStatus, ReadOnlyMemory<byte> Login)
{
    public static GitHubOutcome Stopped(int status)
    {
        return new(StopStatus: status, Login: ReadOnlyMemory<byte>.Empty);
    }

    public static GitHubOutcome Passed(ReadOnlyMemory<byte> login)
    {
        return new(StopStatus: null, Login: login);
    }
}
