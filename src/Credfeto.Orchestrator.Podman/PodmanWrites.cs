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
    public ValueTask<int> RemoveContainerAsync(
        string name,
        bool hideOutput,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        return this.RunAsync(
            arguments: ["rm", "-f", name],
            hideOutput: hideOutput,
            dryRun: dryRun,
            cancellationToken: cancellationToken
        );
    }

    // pull_image: podman pull <image>, its output shown, returning 0 when podman did and 1 when it failed, whatever its
    // status
    public ValueTask<int> PullImageAsync(string image, TextWriter? dryRun, CancellationToken cancellationToken)
    {
        return this.RunAsync(
            arguments: ["pull", image],
            hideOutput: false,
            dryRun: dryRun,
            cancellationToken: cancellationToken
        );
    }

    // cleanup_dangling_images: podman image prune --force, its output hidden, returning 0 whatever podman's status (a
    // failed prune is never fatal, and the function returns 0)
    public async ValueTask<int> PruneImagesAsync(TextWriter? dryRun, CancellationToken cancellationToken)
    {
        _ = await this.RunAsync(
            arguments: ["image", "prune", "--force"],
            hideOutput: true,
            dryRun: dryRun,
            cancellationToken: cancellationToken
        );

        return 0;
    }

    // remove_podman_secrets: one podman secret rm of every name, its output hidden, returning 0 whatever podman's status
    // (a secret already gone is not a failure, and the function returns 0)
    public async ValueTask<int> RemoveSecretsAsync(
        IReadOnlyList<string> names,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        _ = await this.RunAsync(
            arguments: ["secret", "rm", .. names],
            hideOutput: true,
            dryRun: dryRun,
            cancellationToken: cancellationToken
        );

        return 0;
    }

    // create_secret: podman secret create <name> -, its output shown, returning 0 when podman did and 1 when it failed,
    // whatever its status. podman reads the secret from the stdin it inherits from this process, so the secret never
    // passes through the tool; a dry run logs the command and reads nothing.
    public ValueTask<int> CreateSecretAsync(string name, TextWriter? dryRun, CancellationToken cancellationToken)
    {
        return this.RunAsync(
            arguments: ["secret", "create", name, "-"],
            hideOutput: false,
            dryRun: dryRun,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<int> RunAsync(
        IReadOnlyList<string> arguments,
        bool hideOutput,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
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
