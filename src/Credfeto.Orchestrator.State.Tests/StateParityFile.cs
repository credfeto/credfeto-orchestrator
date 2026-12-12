using System.Diagnostics;

namespace Credfeto.Orchestrator.State.Tests;

// A state file a case starts with, under ORCHESTRATOR_STATE_DIR: a directory, a symbolic link to Link, or a regular
// file holding Content, or a FIFO; Mode, when given, the octal permissions it is left with once every file is made
[DebuggerDisplay("Path={Path}")]
public sealed record StateParityFile(
    string Path,
    bool Directory,
    string? Link,
    string Content,
    bool Fifo,
    string? Mode
);
