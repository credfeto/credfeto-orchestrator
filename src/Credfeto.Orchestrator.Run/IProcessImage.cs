using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// What run needs of the process: whether a path can be run, the hard open-files limit, putting back the process state
// the .NET runtime changed at start-up, an entry in the environment execv passes on, and execv, or (slice 117 of ~123)
// starting oneshot as a child as execv would have run it, waiting for it and ending as it ended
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

    // posix_spawn(path, arguments, environ) (slice 117 of ~123): the child gets what execv would have given it, the
    // environment execv passes on (with the entries SetVariable set), this process's descriptors that are not
    // close-on-exec, the dispositions Restore put back (a signal the runtime catches goes back to the default) and the
    // blocked set given. The child's pid, or the error number, negated, when it could not be started.
    int Spawn(ReadOnlySpan<byte> path, IReadOnlyList<ReadOnlyMemory<byte>> arguments, ulong blockedSignals);

    // close(descriptor), for a descriptor handed to the child, which has its own copy
    void Close(int descriptor);

    // Two close-on-exec pipes for oneshot's per-item loop (slice 118 of ~123), or null when they cannot be made
    LoopChannel? OpenLoopChannel();

    // Waits for the child pid to end and returns its wait status as waitpid gives it, or the error number, negated,
    // when it cannot be waited for. Meanwhile each signal in forward (bit n - 1 for signal n) sent to this process is caught
    // and sent on to the child instead, as it would have reached oneshot had run exec replaced itself with it, and
    // (slice 118 of ~123) with a loop, each request the child writes on the loop's channel is answered by its skeleton;
    // once the child writes anything else, or the channel fails, the run stops answering and closes the end it writes,
    // so the child reads the end of the file.
    int WaitForwarding(int pid, ulong forward, LoopService? loop);

    // What this process does for a child that ended with waitStatus: its exit status is returned, for this process to
    // exit with; for a signal that ended it, the same signal is raised on this process with its default disposition,
    // and 128 and the signal's number are returned only when that does not end it
    int EndAs(int waitStatus);
}
