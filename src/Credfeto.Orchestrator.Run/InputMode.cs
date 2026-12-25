namespace Credfeto.Orchestrator.Run;

// How ChildProcess runs a command whose stdin is a pipe it writes its input to: stderr /dev/null (Quiet), the same in
// an asynchronous list (QuietAsynchronous: SIGINT and SIGQUIT ignored), or stderr this process's (Errors)
internal enum InputMode
{
    Quiet,
    QuietAsynchronous,
    Errors,
}
