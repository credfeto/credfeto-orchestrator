using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman;

// Runs coreutils timeout, as lib/podman runs it around podman run: timeout puts itself and podman in a process group of
// their own, signals the group when the duration runs out (and SIGKILLs it after the grace), and exits 124, 137 or the
// container's status, exactly as under bash. Its stdin is /dev/null (this process's, put there once the arguments are
// read) and its stdout and stderr are this process's, which bash has sent to the session's files.
[SupportedOSPlatform("linux")]
public sealed class TimeoutProcessRunner : IPodmanSessionRunner
{
    private const string TIMEOUT = "timeout";

    private readonly IReadOnlyDictionary<string, string?> _environment;
    private readonly Stream? _errors;
    private readonly string _executable;
    private readonly Stream? _output;
    private readonly bool _endedStandardInput;
    private readonly bool _replaceStandardInput;

    public TimeoutProcessRunner()
    {
        this._executable = TIMEOUT;
        this._environment = new Dictionary<string, string?>(StringComparer.Ordinal);
        this._output = null;
        this._errors = null;
        this._replaceStandardInput = true;
        this._endedStandardInput = false;
    }

    // The tests' constructor: environment entries are set, or removed when null, on top of this process's environment,
    // and what timeout and podman print on stdout and stderr is copied to output and errors instead of this process's
    // own; this process's stdin is left alone
    public TimeoutProcessRunner(
        string executable,
        IReadOnlyDictionary<string, string?> environment,
        Stream output,
        Stream errors
    )
    {
        this._executable = executable;
        this._environment = environment;
        this._output = output;
        this._errors = errors;
        this._replaceStandardInput = false;
        this._endedStandardInput = false;
    }

    // A command the tick runs in its own process (slice 133 of 140 of #252): this process's stdin is left alone, and
    // timeout's stdin is a pipe already at its end (read as /dev/null reads: nothing, then end of file), with the
    // command's environment and its stdout and stderr copied to the command's
    public TimeoutProcessRunner(
        string executable,
        IReadOnlyDictionary<string, string?> environment,
        Stream output,
        Stream errors,
        bool endedInput
    )
        : this(executable: executable, environment: environment, output: output, errors: errors)
    {
        this._endedStandardInput = endedInput;
    }

    public async ValueTask<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (this._replaceStandardInput && !NativeMethods.ReplaceStandardInputWithNull())
        {
            throw new PodmanException("/dev/null could not be put on stdin for timeout");
        }

        using Process process = new();
        process.StartInfo = this.StartInfo(arguments);
        process.StartInfo.RedirectStandardInput = this._endedStandardInput;
        Start(process);

        if (this._endedStandardInput)
        {
            process.StandardInput.Close();
        }

        await Task.WhenAll(
            CopyAsync(source: process, errors: false, destination: this._output),
            CopyAsync(source: process, errors: true, destination: this._errors),
            WaitAsync(process: process, cancellationToken: cancellationToken)
        );

        return process.ExitCode;
    }

    // Stopped while the container runs: SIGTERM is passed on, as timeout passes it to podman, and timeout is still
    // waited for, so its status is still the answer
    private static async Task WaitAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            NativeMethods.Terminate(process.Id);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    // The test streams are copied to the end whatever happens, so nothing timeout printed is lost
    private static Task CopyAsync(Process source, bool errors, Stream? destination)
    {
        if (destination is null)
        {
            return Task.CompletedTask;
        }

        Stream stream = errors ? source.StandardError.BaseStream : source.StandardOutput.BaseStream;

        return stream.CopyToAsync(destination: destination, cancellationToken: CancellationToken.None);
    }

    private ProcessStartInfo StartInfo(IReadOnlyList<string> arguments)
    {
        ProcessStartInfo info = new(this._executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = false,
            RedirectStandardOutput = this._output is not null,
            RedirectStandardError = this._errors is not null,
        };

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        foreach ((string name, string? value) in this._environment)
        {
            if (value is null)
            {
                info.Environment.Remove(name);
            }
            else
            {
                info.Environment[name] = value;
            }
        }

        return info;
    }

    private static void Start(Process process)
    {
        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            throw new PodmanException(
                message: $"{process.StartInfo.FileName} could not be started: {exception.Message}",
                innerException: exception
            );
        }
    }
}
