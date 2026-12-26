namespace Credfeto.Orchestrator.Run;

// Where a command the run starts writes its stderr (slice 124 of ~128 of #252, ShellIo): this process's, /dev/null
// ("2> /dev/null") or wherever its stdout went ("2>&1", after the stdout redirection)
public enum ShellErrors
{
    Inherit,
    Null,
    Output,
}
