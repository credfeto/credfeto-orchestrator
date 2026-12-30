namespace Credfeto.Orchestrator.Run;

// Where a command the run starts writes its stderr (slice 124 of ~128 of #252, ShellIo): this process's, /dev/null
// ("2> /dev/null"), wherever its stdout went ("2>&1", after the stdout redirection) or a file opened for it
// ("2> file", ShellIo.ErrorsFile)
public enum ShellErrors
{
    Inherit,
    Null,
    Output,
    File,
}
