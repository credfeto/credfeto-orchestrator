namespace Credfeto.Orchestrator.Run;

// Where a command the run starts writes its stdout (slice 124 of ~128 of #252, ShellIo): this process's, /dev/null
// ("> /dev/null") or a pipe the run reads to its end ("$(cmd)")
public enum ShellOutput
{
    Inherit,
    Null,
    Capture,
}
