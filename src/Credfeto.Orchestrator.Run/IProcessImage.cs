using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// What run needs of the process: whether a path can be run, the hard open-files limit, putting back the process state
// the .NET runtime changed at start-up, an entry in the environment execv passes on, and execv
public interface IProcessImage
{
    // null when the path names a file this process may read and run, else why not
    string? CannotRun(ReadOnlySpan<byte> path);

    // The hard open-files limit (ulong.MaxValue for unlimited), or null when it cannot be read
    ulong? OpenFilesHardLimit();

    // Sets each signal's ignored or default disposition, the blocked set and the soft open-files limit as given; null
    // when done, else what could not be set
    string? Restore(ulong ignoredSignals, ulong blockedSignals, ulong openFiles);

    // Every entry named name removed from the environment execv passes on (libc's environ, which the .NET runtime
    // leaves as the process was given it), then name=value added after the others; null when done, else why not
    string? SetVariable(string name, ReadOnlySpan<byte> value);

    // Every entry named name removed from that environment (slice 116 of ~122); null when done, else why not
    string? UnsetVariable(string name);

    // execv(path, arguments): returns errno only when the exec failed
    int Exec(ReadOnlySpan<byte> path, IReadOnlyList<ReadOnlyMemory<byte>> arguments);
}
