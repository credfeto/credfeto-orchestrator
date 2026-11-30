using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.Podman;

// Each write runs the podman command its lib/podman function runs, with podman's output shown or hidden as the
// function's is, and returns the status the function returns. With a dry-run log the command is only written there,
// one line, as a shell would need it typed (with the redirection that hides its output), and nothing changes.
public sealed class PodmanWrites
{
    public const string DryRunPrefix = "credfeto-orchestrator: podman: dry run: ";

    private const string HIDDEN_OUTPUT_AND_ERRORS = " > /dev/null 2>&1";

    private readonly IPodmanWriteRunner _podman;

    public PodmanWrites(IPodmanWriteRunner podman)
    {
        this._podman = podman;
    }

    // remove_container: podman rm -f <name>, returning 0 when podman did and 1 when it failed, whatever its status
    public async ValueTask<int> RemoveContainerAsync(
        string name,
        bool hideOutput,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> arguments = ["rm", "-f", name];

        if (dryRun is not null)
        {
            string line = DryRunPrefix + ShellQuoting.Join(["podman", .. arguments]);

            await dryRun.WriteLineAsync(
                (hideOutput ? line + HIDDEN_OUTPUT_AND_ERRORS : line).AsMemory(),
                cancellationToken
            );
            await dryRun.FlushAsync(cancellationToken);

            return 0;
        }

        int status = await this._podman.WriteAsync(
            arguments: arguments,
            hideOutput: hideOutput,
            cancellationToken: cancellationToken
        );

        return status == 0 ? 0 : 1;
    }
}
