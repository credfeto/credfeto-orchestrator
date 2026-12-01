using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman;

// credfeto-orchestrator podman <write> ...: runs a lib/podman write itself, with the same podman command, podman's
// stdout and stderr passed straight through, and exits with the status the shell function returns; with --dry-run it
// only logs the podman command it would run, on stderr, and changes nothing
public sealed class PodmanWriteCommandRunner
{
    public const int Usage = 2;

    // The write cannot be done exactly as bash would do it, so lib/podman does it in bash; nothing has been changed
    public const int Refused = 3;

    // podman could not be run
    public const int Failed = 125;

    public const int Cancelled = 130;

    private const string PROGRAM = "credfeto-orchestrator";

    private const string USAGE = """
        Usage: credfeto-orchestrator podman remove-container --name <name> [--hide-output] [--dry-run]
               credfeto-orchestrator podman pull-image --image <image> [--dry-run]
               credfeto-orchestrator podman prune-images [--dry-run]
               credfeto-orchestrator podman remove-secrets --name <name> [--name <name>...] [--dry-run]
               credfeto-orchestrator podman create-secret --name <name> [--dry-run]

        Each write runs the podman command its lib/podman function runs, with podman's stdout and stderr passed
        through (lib/podman sends the tool's stdout to stderr, as it sends podman's, except for create-secret), and
        exits with the status the function returns: remove-container remove_container (podman rm -f <name>;
        --hide-output throws podman's stdout and stderr away, as > /dev/null 2>&1 does), pull-image pull_image (podman
        pull <image>), prune-images cleanup_dangling_images (podman image prune --force, its stdout and stderr thrown
        away; the function returns 0 whatever podman's status), remove-secrets remove_podman_secrets (one podman secret
        rm of every name, its stdout and stderr thrown away; the function returns 0 whatever podman's status) and
        create-secret create_secret (podman secret create <name> -: podman reads the secret from the stdin it inherits
        from the tool, which never reads it). With --dry-run it changes nothing (no container is removed, no image
        pulled or pruned, no secret removed or created, and stdin is not read): it logs on stderr the command it would
        run, quoted as a shell needs it, with the redirection that hides its output.

        Exit codes: 0 podman succeeded (and for every dry run that logged, and every prune or secret removal podman
        ran); 1 podman failed, whatever its status; 2 a usage error; 3 the write cannot be done exactly as bash would
        (an argument that is not UTF-8), so lib/podman does it, stdin unread; 125 podman could not be run.
        """;

    private readonly PodmanWrites _writes;

    public PodmanWriteCommandRunner(IPodmanWriteRunner podman)
    {
        this._writes = new(podman);
    }

    public static PodmanWriteCommandRunner CreateDefault()
    {
        return new(new PodmanProcessRunner());
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            await error.WriteLineAsync($"{PROGRAM}: {problem}".AsMemory(), cancellationToken);
            await error.WriteLineAsync(USAGE.AsMemory(), cancellationToken);

            return Usage;
        }

        // An argument that was not UTF-8 reaches .NET with U+FFFD in it, and could not be handed on to podman as it came
        if (args.Any(argument => argument.Contains(value: '\uFFFD', comparisonType: StringComparison.Ordinal)))
        {
            return await FailAsync(
                error: error,
                message: "an argument is not UTF-8",
                status: Refused,
                cancellationToken: cancellationToken
            );
        }

        try
        {
            return await this.WriteAsync(
                command: command,
                dryRun: command.DryRun ? error : null,
                cancellationToken: cancellationToken
            );
        }
        catch (PodmanException exception)
        {
            return await FailAsync(
                error: error,
                message: exception.Message,
                status: Failed,
                cancellationToken: cancellationToken
            );
        }
        catch (IOException exception)
        {
            return await FailAsync(
                error: error,
                message: exception.Message,
                status: Failed,
                cancellationToken: cancellationToken
            );
        }
        catch (OperationCanceledException)
        {
            return Cancelled;
        }
    }

    private ValueTask<int> WriteAsync(
        PodmanWriteCommand command,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        switch (command.Write)
        {
            case PodmanWrite.REMOVE_CONTAINER:
                return this._writes.RemoveContainerAsync(
                    name: command.Target,
                    hideOutput: command.HideOutput,
                    dryRun: dryRun,
                    cancellationToken: cancellationToken
                );
            case PodmanWrite.PULL_IMAGE:
                return this._writes.PullImageAsync(
                    image: command.Target,
                    dryRun: dryRun,
                    cancellationToken: cancellationToken
                );
            case PodmanWrite.PRUNE_IMAGES:
                return this._writes.PruneImagesAsync(dryRun: dryRun, cancellationToken: cancellationToken);
            case PodmanWrite.REMOVE_SECRETS:
                return this._writes.RemoveSecretsAsync(
                    names: command.Names,
                    dryRun: dryRun,
                    cancellationToken: cancellationToken
                );
            case PodmanWrite.CREATE_SECRET:
                return this._writes.CreateSecretAsync(
                    name: command.Target,
                    dryRun: dryRun,
                    cancellationToken: cancellationToken
                );
            default:
                throw new ArgumentOutOfRangeException(
                    paramName: nameof(command),
                    actualValue: command.Write,
                    message: null
                );
        }
    }

    private static async ValueTask<int> FailAsync(
        TextWriter error,
        string message,
        int status,
        CancellationToken cancellationToken
    )
    {
        await error.WriteLineAsync($"{PROGRAM}: podman: {message}".AsMemory(), cancellationToken);

        return status;
    }
}
