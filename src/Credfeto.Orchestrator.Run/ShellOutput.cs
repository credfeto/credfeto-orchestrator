namespace Credfeto.Orchestrator.Run;

// Where a command the run starts writes its stdout (slice 124 of ~128 of #252, ShellIo): this process's, /dev/null
// ("> /dev/null"), a pipe the run reads to its end ("$(cmd)") or a file opened for it ("> file", ShellIo.OutputFile)
public enum ShellOutput
{
    Inherit,
    Null,
    Capture,
    File,
}
