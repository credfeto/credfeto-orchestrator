using System.Diagnostics;

namespace Credfeto.Orchestrator.State.Tests;

// A file a case of test/fixtures/state-writes-parity.json or state-dirs-parity.json starts with, under
// ORCHESTRATOR_STATE_DIR: a directory, a symbolic link to Link, a hard link to the case's file at HardLink, a FIFO,
// or a regular file holding Content; Mode (octal, empty for the umask's) is set once every file is made, and the times
// of a file or directory marked Old are set to 2001-01-01, a directory's last of all
[DebuggerDisplay("Path={Path}")]
public sealed record StateWritesParityFile(
    string Path,
    bool Directory,
    string? Link,
    string? HardLink,
    bool Fifo,
    string Content,
    string Mode,
    bool Old
);
