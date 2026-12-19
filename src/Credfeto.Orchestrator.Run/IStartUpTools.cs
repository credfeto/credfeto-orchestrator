using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The commands the start-up checks ask, each answered in this process as the tool would answer it run from bash
public interface IStartUpTools
{
    // What credfeto-orchestrator config <arguments> prints on stdout, and its exit status; its own messages go to
    // stderr, as they did from bash
    ValueTask<ToolAnswer> ConfigAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    // What git -C <repository> <arguments> prints on stdout, and its exit status (127 when git cannot be run); its
    // stderr is thrown away (bash's 2>/dev/null)
    ValueTask<ToolAnswer> GitAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    );

    // The exit status of credfeto-orchestrator agent stop-ssh-agent --socket <socket> --user <user>, which prints
    // nothing (bash sent its output and errors to /dev/null)
    ValueTask<int> StopSshAgentAsync(string socket, string user, CancellationToken cancellationToken);
}
