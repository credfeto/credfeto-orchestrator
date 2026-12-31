using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman;

// Runs the podman command line, as lib/podman does: podman finds the same configuration, storage and socket, and its
// stderr goes straight to this process's stderr, so a caller sees exactly what bash's podman would have written there.
// A write's stdout goes straight to this process's stdout too, and a write's podman reads this process's stdin (the
// secret create-secret's podman reads), which this process never reads itself.
public sealed class PodmanProcessRunner : IPodmanRunner, IPodmanWriteRunner
{
    private const string PODMAN = "podman";

    private readonly bool _discardErrors;
    private readonly IReadOnlyDictionary<string, string?> _environment;
    private readonly Stream? _errors;
    private readonly string _executable;
    private readonly Stream? _input;
    private readonly Stream? _output;

    // Whether a command the tick runs in its own process started this podman: a read's stderr is then copied to it
    private readonly bool _ownCommand;
    private readonly ReadOnlyMemory<byte>? _standardInput;
    private readonly string? _workingDirectory;

    public PodmanProcessRunner()
        : this(
            executable: PODMAN,
            workingDirectory: null,
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            discardErrors: false
        ) { }

    // The tests' constructor: environment entries are set, or removed when null, on top of this process's
    // environment, and discardErrors throws podman's stderr away instead of passing it through
    public PodmanProcessRunner(
        string executable,
        string? workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        bool discardErrors
    )
    {
        this._discardErrors = discardErrors;
        this._executable = executable;
        this._workingDirectory = workingDirectory;
        this._environment = environment;
        this._output = null;
        this._errors = null;
        this._input = null;
        this._standardInput = null;
    }

    // The write tests' constructor: what a write's podman prints on stdout and stderr is copied to output and errors
    // instead of this process's own (output a write hides is still thrown away)
    public PodmanProcessRunner(
        string executable,
        string? workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        Stream output,
        Stream errors
    )
        : this(
            executable: executable,
            workingDirectory: workingDirectory,
            environment: environment,
            discardErrors: false
        )
    {
        this._output = output;
        this._errors = errors;
    }

    // The secret tests' constructor: as the write tests' one, with a write's podman reading input as its stdin instead
    // of this process's (closed once input is copied, or once podman stops reading)
    public PodmanProcessRunner(
        string executable,
        string? workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        Stream output,
        Stream errors,
        Stream input
    )
        : this(
            executable: executable,
            workingDirectory: workingDirectory,
            environment: environment,
            output: output,
            errors: errors
        )
    {
        this._input = input;
    }

    // A command the tick runs in its own process (slice 133 of 140 of #252): podman starts as that command's own child
    // would have, with the command's environment (entries set, or removed when null, on top of this process's), the
    // command's stdin bytes as its stdin (this process's stdin, inherited, when null), a read's stderr and a write's
    // stdout and stderr copied to the command's
    public PodmanProcessRunner(
        string executable,
        IReadOnlyDictionary<string, string?> environment,
        Stream output,
        Stream errors,
        ReadOnlyMemory<byte>? standardInput
    )
        : this(executable: executable, workingDirectory: null, environment: environment, output: output, errors: errors)
    {
        this._standardInput = standardInput;
        this._ownCommand = true;
    }

    public async ValueTask<PodmanResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using Process process = new();
        process.StartInfo = this.StartInfo(arguments);
        process.StartInfo.RedirectStandardInput = this._standardInput is not null;
        Start(process);

        try
        {
            using MemoryStream output = new();
            Task fed = this._standardInput is { } bytes
                ? WriteInputAsync(
                    stdin: process.StandardInput.BaseStream,
                    input: bytes,
                    cancellationToken: cancellationToken
                )
                : Task.CompletedTask;
            // podman's stderr is redirected only when it is copied (ReadErrorSink)
            Task errorsCopied = process.StartInfo.RedirectStandardError
                ? this.CopyReadErrorsAsync(
                    errors: process.StandardError.BaseStream,
                    cancellationToken: cancellationToken
                )
                : Task.CompletedTask;
            await process.StandardOutput.BaseStream.CopyToAsync(
                destination: output,
                cancellationToken: cancellationToken
            );
            await errorsCopied;
            await fed;
            await process.WaitForExitAsync(cancellationToken);

            return new(ExitCode: process.ExitCode, Output: output.ToArray());
        }
        catch (OperationCanceledException)
        {
            Kill(process);

            throw;
        }
    }

    public async ValueTask<int> WriteAsync(
        IReadOnlyList<string> arguments,
        bool hideOutput,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        Stream? outputSink = hideOutput ? Stream.Null : this._output;
        Stream? errorSink = hideOutput ? Stream.Null : this._errors;

        using Process process = new();
        process.StartInfo = this.StartInfo(
            arguments: arguments,
            redirectOutput: outputSink is not null,
            redirectErrors: errorSink is not null
        );
        process.StartInfo.RedirectStandardInput = this._input is not null || this._standardInput is not null;
        Start(process);

        try
        {
            await Task.WhenAll(
                this.FeedInputAsync(process: process, cancellationToken: cancellationToken),
                CopyAsync(
                    source: process,
                    errors: false,
                    destination: outputSink,
                    cancellationToken: cancellationToken
                ),
                CopyAsync(source: process, errors: true, destination: errorSink, cancellationToken: cancellationToken)
            );
            await process.WaitForExitAsync(cancellationToken);

            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            Kill(process);

            throw;
        }
    }

    // Copies the test input to podman's stdin and closes it; podman exiting before it has read everything ends the copy
    private async Task FeedInputAsync(Process process, CancellationToken cancellationToken)
    {
        if (this._input is null && this._standardInput is null)
        {
            return;
        }

        try
        {
            await using Stream stdin = process.StandardInput.BaseStream;

            if (this._standardInput is { } bytes)
            {
                await stdin.WriteAsync(buffer: bytes, cancellationToken: cancellationToken);
            }
            else if (this._input is not null)
            {
                await this._input.CopyToAsync(destination: stdin, cancellationToken: cancellationToken);
            }
        }
        catch (IOException)
        {
            // podman closed its stdin without reading all of it
        }
    }

    // A read's stderr copied to where it goes (ReadErrorSink); nothing to copy when it goes straight through
    private Task CopyReadErrorsAsync(Stream errors, CancellationToken cancellationToken)
    {
        Stream? sink = this.ReadErrorSink();

        return sink is null
            ? Task.CompletedTask
            : errors.CopyToAsync(destination: sink, cancellationToken: cancellationToken);
    }

    // Writes a command's stdin bytes to a read's podman and closes its stdin; podman exiting before it has read them all
    // ends the write
    private static async Task WriteInputAsync(
        Stream stdin,
        ReadOnlyMemory<byte> input,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await using (stdin)
            {
                await stdin.WriteAsync(buffer: input, cancellationToken: cancellationToken);
            }
        }
        catch (IOException)
        {
            // podman closed its stdin without reading all of it
        }
    }

    private static Task CopyAsync(Process source, bool errors, Stream? destination, CancellationToken cancellationToken)
    {
        if (destination is null)
        {
            return Task.CompletedTask;
        }

        Stream stream = errors ? source.StandardError.BaseStream : source.StandardOutput.BaseStream;

        return stream.CopyToAsync(destination: destination, cancellationToken: cancellationToken);
    }

    private ProcessStartInfo StartInfo(IReadOnlyList<string> arguments)
    {
        return this.StartInfo(
            arguments: arguments,
            redirectOutput: true,
            redirectErrors: this.ReadErrorSink() is not null
        );
    }

    // Where a read's stderr goes: thrown away (the tests' discardErrors), copied to a command run in the tick's process,
    // or (null) straight through to this process's stderr
    private Stream? ReadErrorSink()
    {
        return (Discarded: this._discardErrors, Copied: this._ownCommand) switch
        {
            (Discarded: true, _) => Stream.Null,
            (Discarded: false, Copied: true) => this._errors,
            _ => null,
        };
    }

    private ProcessStartInfo StartInfo(IReadOnlyList<string> arguments, bool redirectOutput, bool redirectErrors)
    {
        ProcessStartInfo info = new(this._executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = false,
            RedirectStandardOutput = redirectOutput,
            RedirectStandardError = redirectErrors,
        };

        if (this._workingDirectory is not null)
        {
            info.WorkingDirectory = this._workingDirectory;
        }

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

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It has already exited
        }
    }
}
