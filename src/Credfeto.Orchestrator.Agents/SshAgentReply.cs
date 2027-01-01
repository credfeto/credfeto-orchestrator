namespace Credfeto.Orchestrator.Agents;

// What one request to the agent came to: SUCCESS the agent said so, FAILED anything else, KILLED the write hit a closed
// connection, which SIGPIPE makes ssh-add's end
internal enum SshAgentReply
{
    SUCCESS,
    FAILED,
    KILLED,
}
