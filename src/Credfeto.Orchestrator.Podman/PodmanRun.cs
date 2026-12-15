using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.Podman;

// run_container_with_timeout: timeout --kill-after=<k> <duration> podman <arguments>, the arguments (the run
// arguments, the image and the command's arguments, the prompt among them) read from stdin, returning timeout's status
// as it is. The status file tells bash the run started (first line "started", written just before timeout starts) and
// how it ended (timeout's status on the second line), since that status can be any number. A dry run logs one line
// with only the first LoggedArguments arguments shown and the rest counted, so the prompt is never logged, and starts
// nothing.
public sealed class PodmanRun
{
    public const string Started = "started";

    private readonly IPodmanSessionRunner _session;

    public PodmanRun(IPodmanSessionRunner session)
    {
        this._session = session;
    }

    public async ValueTask<int> RunAsync(
        PodmanRunOptions options,
        IReadOnlyList<string> arguments,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        if (options.LoggedArguments > arguments.Count)
        {
            throw new PodmanRefusedException("--logged-arguments is more than the podman arguments given");
        }

        List<string> command = ["--kill-after=" + options.KillAfter, options.Timeout, "podman", .. arguments];

        if (dryRun is not null)
        {
            string line = DryRunLine(options: options, arguments: arguments);
            await dryRun.WriteLineAsync(line.AsMemory(), cancellationToken);
            await dryRun.FlushAsync(cancellationToken);

            return 0;
        }

        await WriteStatusAsync(path: options.StatusFile, text: Started + "\n", cancellationToken: cancellationToken);

        int status;

        try
        {
            status = await this._session.RunAsync(arguments: command, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is PodmanException or OperationCanceledException)
        {
            // timeout never started: an empty status file is no answer, and bash returns 125 without running it
            await WriteStatusAsync(
                path: options.StatusFile,
                text: string.Empty,
                cancellationToken: CancellationToken.None
            );

            throw;
        }

        await AppendStatusAsync(path: options.StatusFile, status: status);

        return status;
    }

    public static string DryRunLine(PodmanRunOptions options, IReadOnlyList<string> arguments)
    {
        string line =
            PodmanWrites.DryRunPrefix
            + ShellQuoting.Join([
                "timeout",
                "--kill-after=" + options.KillAfter,
                options.Timeout,
                "podman",
                .. arguments.Take(options.LoggedArguments),
            ]);
        int hidden = arguments.Count - options.LoggedArguments;

        return hidden == 0
            ? line
            : line + " # " + hidden.ToString(CultureInfo.InvariantCulture) + " more arguments not logged";
    }

    // The status file is bash's (made by mktemp); one that cannot be written refuses the run before anything starts
    private static async ValueTask WriteStatusAsync(string path, string text, CancellationToken cancellationToken)
    {
        try
        {
            await File.WriteAllTextAsync(
                path: path,
                contents: text,
                encoding: Encoding.ASCII,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PodmanRefusedException(
                message: "the status file could not be written: " + exception.Message,
                innerException: exception
            );
        }
    }

    // After the run a status that cannot be written is left out: bash then takes the tool's own exit status, which is
    // the same number, and still never runs the container again
    private static async ValueTask AppendStatusAsync(string path, int status)
    {
        try
        {
            await File.AppendAllTextAsync(
                path: path,
                contents: status.ToString(CultureInfo.InvariantCulture) + "\n",
                encoding: Encoding.ASCII,
                cancellationToken: CancellationToken.None
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left to the tool's exit status
        }
    }
}
