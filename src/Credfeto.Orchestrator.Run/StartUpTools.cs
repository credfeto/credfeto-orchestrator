using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Agents;
using Credfeto.Orchestrator.Config;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.Run;

// The start-up checks' commands, run in this process by the runners the tool's config and agent verbs use, and git
// through the git project's process runner, so each answers exactly as the tool run from bash answered
public sealed class StartUpTools : IStartUpTools
{
    // bash's status for a command it could not find
    private const int NOT_FOUND = 127;

    private readonly TextWriter _error;
    private readonly Func<string, string?> _getVariable;

    // getVariable reads this process's environment, which is the one bash gave the tool; error takes what a command
    // prints on stderr
    public StartUpTools(Func<string, string?> getVariable, TextWriter error)
    {
        this._getVariable = getVariable;
        this._error = error;
    }

    public async ValueTask<ToolAnswer> ConfigAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        await using MemoryStream output = new();
        int status = await new ConfigCommandRunner(this._getVariable).RunAsync(
            args: arguments,
            output: output,
            error: this._error,
            cancellationToken: cancellationToken
        );

        return new(Status: status, Output: output.ToArray());
    }

    public async ValueTask<ToolAnswer> GitAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        try
        {
            GitResult result = await new GitProcessRunner().ReadAsync(
                repository: repository,
                arguments: arguments,
                cancellationToken: cancellationToken
            );

            return new(Status: result.ExitCode, Output: result.Output);
        }
        catch (GitException)
        {
            return new(Status: NOT_FOUND, Output: ReadOnlyMemory<byte>.Empty);
        }
    }

    public ValueTask<int> StopSshAgentAsync(string socket, string user, CancellationToken cancellationToken)
    {
        return AgentCommandRunner
            .CreateDefault(rawArguments: static () => null)
            .RunAsync(
                args: [AgentCommandParser.Verb, "stop-ssh-agent", "--socket", socket, "--user", user],
                error: TextWriter.Null,
                cancellationToken: cancellationToken
            );
    }
}
