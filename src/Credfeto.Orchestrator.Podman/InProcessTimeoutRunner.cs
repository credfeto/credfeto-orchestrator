using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman;

// Runs podman as coreutils timeout ran it around podman run, in this process (slice 137 of 140 of #252), so the tool
// starts no timeout of its own: podman leads a process group of its own, the group is signalled when the duration
// runs out (and SIGKILLed after the grace), and the status is timeout's: 124, 137, the container's status, or 128 + a
// signal the container ended on. An interval timeout would refuse answers 125 with timeout's message, and a podman
// that cannot be run 127 or 126 with timeout's message, as timeout answered them. Podman's stdin is /dev/null and its
// stdout and stderr are this process's, which bash has sent to the session's files.
[SupportedOSPlatform("linux")]
public sealed class InProcessTimeoutRunner : IPodmanSessionRunner
{
    private const int CANCELED = 125;

    private const int CANNOT_RUN = 126;

    private const int NOT_FOUND = 127;

    private const int NO_SUCH_FILE = 2;

    private const string PATH = "PATH";

    private const string TRY_HELP = "Try 'timeout --help' for more information.\n";

    // glibc's execvp's search when PATH is not set
    private const string DEFAULT_PATH = "/bin:/usr/bin";

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly IReadOnlyDictionary<string, string?> _environment;
    private readonly Stream? _errors;
    private readonly Stream? _output;

    public InProcessTimeoutRunner()
    {
        this._environment = new Dictionary<string, string?>(StringComparer.Ordinal);
        this._output = null;
        this._errors = null;
    }

    // A command the tick runs in its own process (slice 133 of 140 of #252), and the tests: environment entries are
    // set, or removed when null, on top of this process's environment, and what podman prints on stdout and stderr is
    // copied to output and errors instead of this process's own
    public InProcessTimeoutRunner(IReadOnlyDictionary<string, string?> environment, Stream output, Stream errors)
    {
        this._environment = environment;
        this._output = output;
        this._errors = errors;
    }

    public async ValueTask<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        TimeoutCommand command = TimeoutCommand.Parse(arguments);

        if (command.InvalidInterval is { } invalid)
        {
            string refused = "timeout: invalid time interval \u2018" + invalid + "\u2019\n" + TRY_HELP;
            await this.ReportAsync(refused);

            return CANCELED;
        }

        IReadOnlyDictionary<string, string> environment = this.Environment();
        string program = command.Command[0];
        string? path = environment.GetValueOrDefault(PATH);
        IReadOnlyList<string> candidates = Candidates(name: program, path: path);
        IReadOnlyList<byte[]> argv = [.. command.Command.Select(Utf8.GetBytes)];
        IReadOnlyList<byte[]> envp = [.. environment.Select(Entry)];
        using TimedProcessGroup? group = TimedProcessGroup.Start(
            candidates: candidates,
            arguments: argv,
            environment: envp,
            captured: this._output is not null,
            error: out int error
        );

        if (group is null)
        {
            string reason = Marshal.GetPInvokeErrorMessage(error);
            string failed = "timeout: failed to run command \u2018" + program + "\u2019: " + reason + "\n";
            await this.ReportAsync(failed);

            return error == NO_SUCH_FILE ? NOT_FOUND : CANNOT_RUN;
        }

        return await this.WatchAsync(group: group, command: command, cancellationToken: cancellationToken);
    }

    // Stopped while the container runs: timeout passed the SIGTERM on and was still waited for, so its status is still
    // the answer
    private async Task<int> WatchAsync(
        TimedProcessGroup group,
        TimeoutCommand command,
        CancellationToken cancellationToken
    )
    {
        group.Arm(duration: command.Duration, killAfter: command.KillAfter);

        int status;

        await using (cancellationToken.Register(group.Stop))
        {
            status = await group.WaitAsync(output: this._output, errors: this._errors);
        }

        if (group.DumpedCore && status != TimedProcessGroup.Killed)
        {
            await this.ReportAsync("timeout: the monitored command dumped core\n");
        }

        return status;
    }

    // The paths execvp tries for name: name itself when it holds a slash, else name in each directory of path (an
    // empty one the working directory)
    private static IReadOnlyList<string> Candidates(string name, string? path)
    {
        return name switch
        {
            "" => [],
            _ when name.Contains('/', StringComparison.Ordinal) => [name],
            _ => Search(name: name, path: path ?? DEFAULT_PATH),
        };
    }

    private static IReadOnlyList<string> Search(string name, string path)
    {
        return [.. path.Split(':').Select(directory => directory.Length == 0 ? name : directory + "/" + name)];
    }

    // NAME=value, as the environment block holds it
    private static byte[] Entry(KeyValuePair<string, string> variable)
    {
        string entry = variable.Key + "=" + variable.Value;

        return Utf8.GetBytes(entry);
    }

    private IReadOnlyDictionary<string, string> Environment()
    {
        Dictionary<string, string> environment = [with(StringComparer.Ordinal)];

        foreach (DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
        {
            environment[(string)entry.Key] = entry.Value as string ?? string.Empty;
        }

        foreach ((string name, string? value) in this._environment)
        {
            if (value is null)
            {
                _ = environment.Remove(name);
            }
            else
            {
                environment[name] = value;
            }
        }

        return environment;
    }

    // What timeout printed on its stderr
    private async Task ReportAsync(string message)
    {
        byte[] bytes = Utf8.GetBytes(message);

        if (this._errors is not null)
        {
            await this._errors.WriteAsync(bytes, CancellationToken.None);
            await this._errors.FlushAsync(CancellationToken.None);

            return;
        }

        await using Stream errors = Console.OpenStandardError();
        await errors.WriteAsync(bytes, CancellationToken.None);
        await errors.FlushAsync(CancellationToken.None);
    }
}
