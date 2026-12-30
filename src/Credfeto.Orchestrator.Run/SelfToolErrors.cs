namespace Credfeto.Orchestrator.Run;

// Where a command run in this process writes its stderr: this process's, nowhere (2>/dev/null) or with its stdout
// (2>&1)
public enum SelfToolErrors
{
    Own,
    Discarded,
    Output,
}
