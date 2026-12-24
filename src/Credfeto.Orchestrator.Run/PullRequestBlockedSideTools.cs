using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// PullRequestBlockedSide's commands and checks, run as the child oneshot's bash ran them (slice 121 of ~128 of #252):
// posix_spawn with bash's redirections (ChildProcess) and the signal mask bash's children got (run's
// --blocked-signals), the commands found and the child's standard files, umask and cgroup checked as
// PullRequestBlockedTools does; a here-document made as bash makes one (HereString); the info and warn lines written
// straight to this process's stdout and stderr, as lib/core's
[SupportedOSPlatform("linux")]
public sealed class PullRequestBlockedSideTools : IPullRequestBlockedSideTools
{
    private const uint FILE_TYPE = 0xF000;

    private const uint REGULAR_FILE = 0x8000;

    private readonly ulong _blockedSignals;
    private readonly PullRequestBlockedTools _checks;

    public PullRequestBlockedSideTools(ulong blockedSignals)
    {
        this._blockedSignals = blockedSignals;
        this._checks = new(blockedSignals);
    }

    public bool SameWorkingDirectory(int child)
    {
        return this._checks.SameWorkingDirectory(child);
    }

    public byte[]? Find(IReadOnlyList<string> directories, string name)
    {
        return this._checks.Find(directories: directories, name: name);
    }

    public bool CanRun(ReadOnlySpan<byte> path)
    {
        return this._checks.CanRun(path);
    }

    public bool SameStandardFiles(int child)
    {
        return this._checks.SameStandardFiles(child);
    }

    public bool SameSettings(int child)
    {
        return this._checks.SameSettings(child);
    }

    public ChildOutput ReadFromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    )
    {
        return ChildProcess.ReadFromInputQuietly(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals,
            input: input
        );
    }

    public ChildOutput ReadQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        return ChildProcess.ReadQuietly(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals
        );
    }

    public ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        return this._checks.ReadFromNull(path: path, arguments: arguments, environment: environment);
    }

    public int RunFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        return this._checks.RunFromNull(path: path, arguments: arguments, environment: environment);
    }

    // The body on a pipe, or a temporary file in the children's TMPDIR, as bash 5.3's here_document_to_fd makes it
    public ChildOutput ReadHereDocument(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> body
    )
    {
        byte[] directory = HereString.TemporaryDirectory(environment);
        int input = HereString.Open(content: body.Span, temporaryDirectory: directory);

        if (input < 0)
        {
            return new(Status: ChildProcess.CannotRun, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        try
        {
            return ChildProcess.ReadFromDescriptor(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: this._blockedSignals,
                input: input
            );
        }
        finally
        {
            _ = NativeMethods.Close(input);
        }
    }

    public int Run(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        bool discardOutput
    )
    {
        return ChildProcess.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            discardOutput: discardOutput,
            blockedSignals: this._blockedSignals
        );
    }

    public bool IsRegularFile(ReadOnlySpan<byte> path)
    {
        ShellFileStatus? status = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            follow: true,
            error: out _
        );

        return status is { } found && (found.Mode & FILE_TYPE) == REGULAR_FILE;
    }

    public void Info(ReadOnlySpan<byte> message)
    {
        bool terminal = Terminal.Is(Terminal.OUTPUT);
        byte[] line = BashLog.InfoLine(message: message, terminal: terminal);
        _ = PullRequestReadTools.WriteAll(descriptor: Terminal.OUTPUT, bytes: line);
    }

    public void Warn(ReadOnlySpan<byte> message)
    {
        this._checks.Warn(message);
    }
}
