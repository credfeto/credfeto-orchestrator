using System;
using System.Collections.Generic;
using System.Diagnostics;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// What a walk of a directory (SessionTools.Files and Idle, slice 130 of 141 of #252) found: the regular files' names,
// whether one of them is recent (when Recent judges that) and whether a directory or entry could not be read
[DebuggerDisplay("Files={Files.Count}, AnyRecent={AnyRecent}, Failed={Failed}")]
internal sealed record FileWalk(Func<ShellFileStatus, bool>? Recent)
{
    public List<string> Files { get; } = [];

    public bool AnyRecent { get; private set; }

    public bool Failed { get; set; }

    public void Found(string name, ShellFileStatus status)
    {
        this.Files.Add(name);

        if (this.Recent is not null && this.Recent(status))
        {
            this.AnyRecent = true;
        }
    }
}
