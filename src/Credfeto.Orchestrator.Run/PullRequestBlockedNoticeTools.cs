using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// PullRequestBlockedNotice's commands and checks, run as the child oneshot's bash ran them (slice 122 of ~128 of
// #252): posix_spawn with bash's redirections (ChildProcess) and the signal mask bash's children got (run's
// --blocked-signals), the commands found and the child's standard files, umask and cgroup checked as
// PullRequestBlockedTools does; a here-string made as bash makes one (HereString); the marker written as bash's
// printf with > writes it; the warning lines written straight to this process's stderr, as lib/core's
[SupportedOSPlatform("linux")]
public sealed class PullRequestBlockedNoticeTools : IPullRequestBlockedNoticeTools
{
    private const uint FILE_TYPE = 0xF000;

    private const uint REGULAR_FILE = 0x8000;

    private const uint DIRECTORY = 0x4000;

    // W_OK | X_OK, AT_EACCESS
    private const int CREATE_IN = 3;

    private const int EFFECTIVE_IDS = 0x200;

    // O_WRONLY | O_CREAT | O_TRUNC and the mode bash's > creates a file with
    private const int WRITE_CREATE_TRUNCATE = 0x241;

    private const int SHELL_MODE = 438;

    private static readonly byte[] MarkerText = "blocked\n"u8.ToArray();

    private readonly ulong _blockedSignals;
    private readonly PullRequestBlockedTools _checks;

    public PullRequestBlockedNoticeTools(ulong blockedSignals)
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

    public ChildOutput Capture(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        return ChildProcess.Capture(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals
        );
    }

    // The text and its newline on a pipe, or a temporary file in the children's TMPDIR, as bash 5.3 makes a here-string
    public ChildOutput ReadHereString(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> text
    )
    {
        byte[] directory = HereString.TemporaryDirectory(environment);
        byte[] content = [.. text.Span, (byte)'\n'];
        int input = HereString.Open(content: content, temporaryDirectory: directory);

        if (input < 0)
        {
            return new(Status: ChildProcess.CannotRun, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        try
        {
            return ChildProcess.ReadFromDescriptorQuietly(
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

    public ChildOutput ReadFromInputAsynchronously(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    )
    {
        return ChildProcess.ReadFromInputQuietlyAsynchronously(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals,
            input: input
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
        return Mode(path: path, follow: true) is { } mode && (mode & FILE_TYPE) == REGULAR_FILE;
    }

    public bool Exists(ReadOnlySpan<byte> path)
    {
        return Mode(path: path, follow: false) is not null;
    }

    public bool IsWritableDirectory(ReadOnlySpan<byte> path)
    {
        bool directory = Mode(path: path, follow: true) is { } mode && (mode & FILE_TYPE) == DIRECTORY;

        return directory
            && UnixFiles.AccessAt(
                directory: UnixFiles.WorkingDirectory,
                path: path,
                access: CREATE_IN,
                flags: EFFECTIVE_IDS
            ) == 0;
    }

    public void MakeDirectoryParents(ReadOnlySpan<byte> directory)
    {
        _ = LocalSteps.MakeDirectoryParents(directory);
    }

    public void WriteMarker(ReadOnlySpan<byte> path)
    {
        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: WRITE_CREATE_TRUNCATE,
            mode: SHELL_MODE,
            error: out _
        );

        if (descriptor < 0)
        {
            return;
        }

        _ = UnixFiles.WriteAll(descriptor: descriptor, content: MarkerText);
        _ = UnixFiles.CloseDescriptor(descriptor);
    }

    public void Warn(ReadOnlySpan<byte> message)
    {
        this._checks.Warn(message);
    }

    private static uint? Mode(ReadOnlySpan<byte> path, bool follow)
    {
        ShellFileStatus? status = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            follow: follow,
            error: out _
        );

        return status?.Mode;
    }
}
