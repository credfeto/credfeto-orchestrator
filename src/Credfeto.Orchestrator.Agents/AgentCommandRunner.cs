using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Agents;

// credfeto-orchestrator agent ...: answers a read-only ssh-agent query as the lib/podman function's ssh-add would,
// printing nothing and exiting with the status the function returns (4 standing for ssh-add's 2), or stops the run's
// ssh-agent as stop_ssh_agent's pkill would
public sealed class AgentCommandRunner
{
    public const int NoKeys = 1;

    public const int Usage = 2;

    // The query cannot be answered exactly as bash would answer it, so lib/podman answers it in bash
    public const int Refused = 3;

    // Nothing could be connected to at the socket: ssh-add's exit 2, which is this tool's usage error
    public const int Unreachable = 4;

    // Stopped by SIGINT or SIGTERM
    public const int Cancelled = 130;

    private const string PROGRAM = "credfeto-orchestrator";

    private const string USAGE = """
        Usage: credfeto-orchestrator agent ssh-key-state --socket <path>
               credfeto-orchestrator agent stop-ssh-agent --socket <path> --user <name>

        ssh-key-state asks the ssh-agent at the socket for its keys, sending only the identities request ssh-add -l
        sends, and exits as ssh_agent_key_state returns: 0 the agent holds a key ssh-add would list; 1 it holds none,
        or its reply is an error or one ssh-add rejects; 4 nothing could be connected to, or the path is empty
        (ssh-add's 2). The path is used as ssh-add uses SSH_AUTH_SOCK: its bytes, cut to 107, a leading @ naming a
        file. It prints nothing.

        stop-ssh-agent sends SIGTERM to every process pkill -u <name> -f "ssh-agent -a <path>" would signal, as
        stop_ssh_agent does, and exits 0 whether or not there were any. It prints nothing.

        Exit codes: 0, 1 or 4 the answer; 2 a usage error; 3 the query cannot be answered exactly as ssh-add or pkill
        would, so lib/podman runs them: for ssh-key-state, a certificate signed by an ML-DSA-44 with ed25519 CA on a
        platform with no ML-DSA (unless its ed25519 half fails, or a later key fails the listing), or a socket path
        that is not UTF-8 whose bytes cannot be read from the command line; for stop-ssh-agent, a socket path holding a
        regular-expression special character other than '.' or anything outside printable ASCII, a user name not in
        /etc/passwd, or a process of that user whose command line could match only through bytes outside printable
        ASCII or past byte 4095 (nothing is signalled then).
        """;

    private readonly ISshAgentKeyState _keys;
    private readonly Func<IReadOnlyList<ReadOnlyMemory<byte>>?> _rawArguments;
    private readonly ISshAgentStopper _stopper;

    // rawArguments gives the bytes of the process's command line, the program first (ProcessArguments.ReadOwn), or
    // null when they cannot be read; it is asked only for a socket path that was not UTF-8
    public AgentCommandRunner(
        ISshAgentKeyState keys,
        ISshAgentStopper stopper,
        Func<IReadOnlyList<ReadOnlyMemory<byte>>?> rawArguments
    )
    {
        this._keys = keys;
        this._stopper = stopper;
        this._rawArguments = rawArguments;
    }

    public static AgentCommandRunner CreateDefault(Func<IReadOnlyList<ReadOnlyMemory<byte>>?> rawArguments)
    {
        return new(keys: new SshAgentKeyState(), stopper: SshAgentStopper.CreateDefault(), rawArguments: rawArguments);
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        AgentCommand? command = AgentCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            await error.WriteLineAsync($"{PROGRAM}: {problem}".AsMemory(), cancellationToken);
            await error.WriteLineAsync(USAGE.AsMemory(), cancellationToken);

            return Usage;
        }

        try
        {
            return command.Query == AgentQuery.STOP_SSH_AGENT
                ? await this.StopAsync(command: command, cancellationToken: cancellationToken)
                : await this.KeyStateAsync(command: command, cancellationToken: cancellationToken);
        }
        catch (AgentRefusedException exception)
        {
            await error.WriteLineAsync($"{PROGRAM}: agent: {exception.Message}".AsMemory(), cancellationToken);

            return Refused;
        }
        catch (OperationCanceledException)
        {
            return Cancelled;
        }
    }

    private async ValueTask<int> KeyStateAsync(AgentCommand command, CancellationToken cancellationToken)
    {
        SshKeyState state = await this._keys.KeyStateAsync(
            socket: AgentSocketPath.Bytes(socket: command.Socket, rawArguments: this._rawArguments),
            cancellationToken: cancellationToken
        );

        return state switch
        {
            SshKeyState.KEYS => 0,
            SshKeyState.NO_KEYS => NoKeys,
            _ => Unreachable,
        };
    }

    private async ValueTask<int> StopAsync(AgentCommand command, CancellationToken cancellationToken)
    {
        await this._stopper.StopAsync(socket: command.Socket, user: command.User, cancellationToken: cancellationToken);

        return 0;
    }
}
