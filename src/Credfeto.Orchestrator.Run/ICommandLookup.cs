using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// How the run finds the commands it runs for the child oneshot as that oneshot's bash finds them (slices 119 and 120
// of ~127 of #252)
public interface ICommandLookup
{
    // Whether this process works in the same directory as the child oneshot (pid), so the commands run where bash ran
    // them
    bool SameWorkingDirectory(int child);

    // The path bash runs name from, searching directories as it does, or null when it finds none
    byte[]? Find(IReadOnlyList<string> directories, string name);

    // Whether bash could run a command named by a path (one holding a "/"): an executable file
    bool CanRun(ReadOnlySpan<byte> path);
}
