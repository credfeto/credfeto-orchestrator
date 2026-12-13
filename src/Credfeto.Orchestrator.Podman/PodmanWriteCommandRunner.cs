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

    // The write cannot be done exactly as bash would do it; nothing has been changed. lib/podman does the removal, the
    // prune and the secret removal in bash instead, and takes a refused pull or secret creation as failed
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
               credfeto-orchestrator podman run-container --timeout <duration> --kill-after <duration>
                   --logged-arguments <n> --status-file <file> [--dry-run]   (podman's arguments on stdin)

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

        run-container is run_container_with_timeout: it reads podman's arguments from stdin, each ended by a NUL (the
        run arguments, the image and the command's arguments, the prompt among them), puts /dev/null on stdin, runs
        timeout --kill-after=<duration> <duration> podman <arguments> with its stdout and stderr passed through, and
        exits with timeout's status as it is (0, the container's status, 124 when the duration ran out, 137 when
        timeout had to SIGKILL it, 125 to 127 from timeout, 128 + n for a signal). Just before timeout starts it writes
        "started" to the status file, and timeout's status on a second line once it has ended; SIGTERM or SIGINT then
        sends timeout SIGTERM and still waits for it. The arguments on stdin are never written anywhere: --dry-run
        reads them, logs the command with only the first --logged-arguments of them shown and the rest counted, and
        starts nothing.

        Exit codes: 0 podman succeeded (and for every dry run that logged, and every prune or secret removal podman
        ran); 1 podman failed, whatever its status; 2 a usage error; 3 the write cannot be done exactly as bash would
        (an argument that is not UTF-8, or holds U+FFFD), stdin unread: lib/podman then does a removal, prune or
        secret removal in bash, and takes a pull or secret creation as failed; 125 podman could not be run.
        run-container exits with timeout's status once the status file says "started"; before that, 2 is a usage
        error, 3 a run it cannot do exactly as bash would (an argument that is not UTF-8, stdin not NUL-ended or
        empty, --logged-arguments above the arguments given, a status file it cannot write), 125 timeout could not be
        started, and the status file is left empty.
        """;

    private readonly Func<Stream> _input;
    private readonly PodmanRun? _run;
    private readonly PodmanWrites _writes;

    // A runner for every write but run-container, which it reports as a failure to run podman
    public PodmanWriteCommandRunner(IPodmanWriteRunner podman)
    {
        this._writes = new(podman);
        this._run = null;
        this._input = static () => Stream.Null;
    }

    // input opens the stream run-container reads podman's arguments from
    public PodmanWriteCommandRunner(IPodmanWriteRunner podman, IPodmanSessionRunner session, Func<Stream> input)
    {
        this._writes = new(podman);
        this._run = new(session);
        this._input = input;
    }

    // Containers run on Linux only (the session runner puts /dev/null on stdin and signals timeout through libc)
    public static PodmanWriteCommandRunner CreateDefault()
    {
        PodmanProcessRunner podman = new();

        if (!OperatingSystem.IsLinux())
        {
            return new(podman);
        }

        return new(podman: podman, session: new TimeoutProcessRunner(), input: Console.OpenStandardInput);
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
        catch (PodmanRefusedException exception)
        {
            return await FailAsync(
                error: error,
                message: exception.Message,
                status: Refused,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is PodmanException or IOException)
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
            case PodmanWrite.RUN_CONTAINER:
                return this.RunContainerAsync(command: command, dryRun: dryRun, cancellationToken: cancellationToken);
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

    private async ValueTask<int> RunContainerAsync(
        PodmanWriteCommand command,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        if (this._run is null || command.Run is null)
        {
            throw new PodmanException("this runner cannot run containers");
        }

        IReadOnlyList<string> arguments;

        await using (Stream input = this._input())
        {
            arguments = await PodmanRunArguments.ReadAsync(input: input, cancellationToken: cancellationToken);
        }

        return await this._run.RunAsync(
            options: command.Run,
            arguments: arguments,
            dryRun: dryRun,
            cancellationToken: cancellationToken
        );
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
