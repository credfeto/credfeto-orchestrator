using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The standard files of a tool command run in this process (slice 134 of 140 of #252, SelfCommands), as bash set them
// up for the child: stdin a pipe of bytes, /dev/null, this process's own or a here-string's descriptor; stdout a pipe
// read to its end, /dev/null, this process's own, a descriptor already open or a file opened for it; stderr this
// process's, /dev/null, stdout's or a file opened for it. Opened for the command, closed after it
[SupportedOSPlatform("linux")]
internal sealed class OwnFiles : IDisposable
{
    // O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, as bash opens a ">" redirection's file, with mode 0666
    private const int WRITE_CREATE_TRUNCATE = 0x1 | 0x40 | 0x200 | 0x80000;

    private const int SHELL_MODE = 0x1B6;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly MemoryStream? _collected;
    private readonly TextWriter _error;
    private readonly Stream _errors;
    private readonly Stream? _errorsFile;
    private readonly ReadOnlyMemory<byte> _input;
    private readonly Stream _output;
    private readonly Stream? _outputFile;
    private readonly Stream? _ownErrors;
    private readonly Stream? _ownOutput;
    private readonly bool _inputInherited;
    private readonly StreamWriter? _writer;

    public OwnFiles(ShellIo io, int outputDescriptor)
    {
        this._input = InputOf(io);
        this._inputInherited = io.Input == ShellInput.Inherit;
        this.Opened = true;

        if (outputDescriptor >= 0)
        {
            this._outputFile = new DescriptorStream(descriptor: outputDescriptor, owned: false);
        }
        else if (io.Output == ShellOutput.Capture)
        {
            this._collected = new();
        }
        else if (io.Output == ShellOutput.File)
        {
            this._outputFile = OpenFile(io.OutputFile);
            this.Opened = this._outputFile is not null;
        }
        else if (io.Output == ShellOutput.Inherit)
        {
            this._ownOutput = Console.OpenStandardOutput();
        }

        // A program the command starts copies its stdout and stderr in at the same time, so every write is serialised
        Stream target = this._collected ?? this._outputFile ?? this._ownOutput ?? Stream.Null;
        this._output = Stream.Synchronized(target);

        switch (io.Errors)
        {
            case ShellErrors.Null:
                this._error = TextWriter.Null;
                this._errors = Stream.Null;

                break;
            case ShellErrors.Output:
                this._writer = new(stream: this._output, encoding: Utf8, leaveOpen: true) { AutoFlush = true };
                this._error = this._writer;
                this._errors = this._output;

                break;
            case ShellErrors.File:
                this._errorsFile = this.Opened ? OpenFile(io.ErrorsFile) : null;
                this.Opened = this._errorsFile is not null;
                this._errors = this._errorsFile ?? Stream.Null;
                this._writer = new(stream: this._errors, encoding: Utf8, leaveOpen: true) { AutoFlush = true };
                this._error = this._writer;

                break;
            default:
                this._ownErrors = Console.OpenStandardError();
                this._errors = this._ownErrors;
                this._error = Console.Error;

                break;
        }
    }

    // Whether every file a redirection names could be opened
    public bool Opened { get; }

    public SelfToolIo Io(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        return new(
            Input: this._input,
            Output: this._output,
            Error: this._error,
            Errors: this._errors,
            Variable: SelfToolRun.Variables(environment),
            Environment: environment
        )
        {
            InputInherited = this._inputInherited,
        };
    }

    public ReadOnlyMemory<byte> Collected()
    {
        return this._collected?.ToArray() ?? ReadOnlyMemory<byte>.Empty;
    }

    public void Dispose()
    {
        this._error.Flush();
        this._writer?.Dispose();
        this._output.Dispose();
        this._collected?.Dispose();
        this._outputFile?.Dispose();
        this._ownOutput?.Dispose();
        this._errorsFile?.Dispose();
        this._ownErrors?.Dispose();
    }

    // stdin's bytes: a pipe's, nothing for /dev/null (and for this process's own stdin, which the command reads
    // itself), and a descriptor already open (a here-string: a pipe or an unlinked file holding all of its text) read
    // to its end, as the child would have read it
    private static ReadOnlyMemory<byte> InputOf(ShellIo io)
    {
        switch (io.Input)
        {
            case ShellInput.Bytes:
                return io.Bytes;
            case ShellInput.Descriptor:
                return ChildProcess.ReadToEnd(io.Descriptor);
            default:
                return ReadOnlyMemory<byte>.Empty;
        }
    }

    // A redirection's file opened as bash opened it; the path is NUL-terminated
    private static DescriptorStream? OpenFile(ReadOnlyMemory<byte> path)
    {
        ReadOnlySpan<byte> name = path.Span;

        if (!name.IsEmpty && name[^1] == 0)
        {
            name = name[..^1];
        }

        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: name,
            flags: WRITE_CREATE_TRUNCATE,
            mode: SHELL_MODE,
            error: out _
        );

        return descriptor < 0 ? null : new DescriptorStream(descriptor: descriptor, owned: true);
    }
}
