using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git;

// Runs the git command line, as lib/git does: git finds the same config, ssh and credential helpers, and its
// stderr goes straight to this process's stderr, so a caller sees exactly what bash's git would have written there.
// A write's stdout goes straight to this process's stdout too.
public sealed class GitProcessRunner : IGitRunner, IGitWriteRunner
{
    private const string GIT = "git";

    private readonly bool _discardErrors;
    private readonly IReadOnlyDictionary<string, string?> _environment;
    private readonly Stream? _errors;
    private readonly string _executable;
    private readonly Stream? _output;
    private readonly ReadOnlyMemory<byte>? _standardInput;
    private readonly string? _workingDirectory;

    public GitProcessRunner()
        : this(
            executable: GIT,
            workingDirectory: null,
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            discardErrors: false
        ) { }

    // The tests' constructor: environment entries are set, or removed when null, on top of this process's
    // environment, and discardErrors throws git's stderr away instead of passing it through
    public GitProcessRunner(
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
        this._standardInput = null;
    }

    // The write tests' constructor: what a write's git prints on stdout and stderr is copied to output and errors
    // instead of this process's own (stderr a write hides is still thrown away)
    public GitProcessRunner(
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

    // A command the tick runs in its own process (slice 133 of 140 of #252): git starts as that command's own child
    // would have, with the command's environment (entries set, or removed when null, on top of this process's), the
    // command's stdin bytes as its stdin (this process's stdin, inherited, when null), and its stdout and stderr copied
    // to the command's
    public GitProcessRunner(
        string executable,
        IReadOnlyDictionary<string, string?> environment,
        Stream output,
        Stream errors,
        ReadOnlyMemory<byte>? standardInput
    )
        : this(executable: executable, workingDirectory: null, environment: environment, output: output, errors: errors)
    {
        this._standardInput = standardInput;
    }

    public ValueTask<GitResult> RunAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        return this.RunProcessAsync(
            repository: repository,
            arguments: arguments,
            capture: true,
            discardOutput: false,
            discardErrors: this._discardErrors,
            input: null,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<GitResult> RunWithInputAsync(
        string repository,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> input,
        CancellationToken cancellationToken
    )
    {
        return this.RunProcessAsync(
            repository: repository,
            arguments: arguments,
            capture: true,
            discardOutput: false,
            discardErrors: this._discardErrors,
            input: input,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<GitResult> ReadAsync(
        string? repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        return this.RunProcessAsync(
            repository: repository,
            arguments: arguments,
            capture: true,
            discardOutput: false,
            discardErrors: true,
            input: null,
            cancellationToken: cancellationToken
        );
    }

    public async ValueTask<int> WriteAsync(
        string? repository,
        IReadOnlyList<string> arguments,
        bool hideOutput,
        bool hideErrors,
        CancellationToken cancellationToken
    )
    {
        GitResult result = await this.RunProcessAsync(
            repository: repository,
            arguments: arguments,
            capture: false,
            discardOutput: hideOutput,
            discardErrors: hideErrors,
            input: null,
            cancellationToken: cancellationToken
        );

        return result.ExitCode;
    }

    // capture keeps stdout for the answer; otherwise it is thrown away (discardOutput) or goes to the write tests'
    // output, or straight through. input, when given, is written to git's stdin, which is then closed; otherwise git
    // inherits this process's stdin
    private async ValueTask<GitResult> RunProcessAsync(
        string? repository,
        IReadOnlyList<string> arguments,
        bool capture,
        bool discardOutput,
        bool discardErrors,
        ReadOnlyMemory<byte>? input,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        ReadOnlyMemory<byte>? stdin = input ?? this._standardInput;
        Stream? errorSink = discardErrors ? Stream.Null : this._errors;
        using MemoryStream captured = new();
        Stream? outputSink = capture ? captured : OutputSink(discardOutput: discardOutput, output: this._output);

        using Process process = new();
        process.StartInfo = this.StartInfo(
            repository: repository,
            arguments: arguments,
            redirectOutput: outputSink is not null,
            redirectErrors: errorSink is not null
        );
        process.StartInfo.RedirectStandardInput = stdin is not null;
        Start(process);

        try
        {
            await Task.WhenAll(
                stdin is null
                    ? Task.CompletedTask
                    : WriteInputAsync(process: process, input: stdin.Value, cancellationToken: cancellationToken),
                errorSink is null
                    ? Task.CompletedTask
                    : process.StandardError.BaseStream.CopyToAsync(
                        destination: errorSink,
                        cancellationToken: cancellationToken
                    ),
                outputSink is null
                    ? Task.CompletedTask
                    : process.StandardOutput.BaseStream.CopyToAsync(
                        destination: outputSink,
                        cancellationToken: cancellationToken
                    )
            );
            await process.WaitForExitAsync(cancellationToken);

            return new(ExitCode: process.ExitCode, Output: captured.ToArray());
        }
        catch (OperationCanceledException)
        {
            Kill(process);

            throw;
        }
    }

    // Closes the writer and the pipe under it, so git reads the end of its input; a pipe git has already closed
    // fails the writer's flush, with nothing left to send
    private static void CloseInput(Process process)
    {
        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // git closed its end of the pipe first
        }
    }

    private static async Task WriteInputAsync(
        Process process,
        ReadOnlyMemory<byte> input,
        CancellationToken cancellationToken
    )
    {
        Stream stdin = process.StandardInput.BaseStream;

        try
        {
            await stdin.WriteAsync(buffer: input, cancellationToken: cancellationToken);
            await stdin.FlushAsync(cancellationToken);
        }
        catch (IOException)
        {
            // git exited without reading all of its input, as a git that reads none of a command's stdin does
        }

        CloseInput(process);
    }

    private static Stream? OutputSink(bool discardOutput, Stream? output)
    {
        return discardOutput ? Stream.Null : output;
    }

    private ProcessStartInfo StartInfo(
        string? repository,
        IReadOnlyList<string> arguments,
        bool redirectOutput,
        bool redirectErrors
    )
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

        if (repository is not null)
        {
            info.ArgumentList.Add("-C");
            info.ArgumentList.Add(repository);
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
            throw new GitException(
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
