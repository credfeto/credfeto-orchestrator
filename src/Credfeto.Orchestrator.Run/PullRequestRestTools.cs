using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// PullRequestRest's commands and checks, run as the child oneshot's bash ran them (slice 124 of ~128 of #252):
// posix_spawn with bash's redirections (ChildProcess.Shell) and the signal mask bash's children got (run's
// --blocked-signals), the commands found and the child's standard files, umask and cgroup checked as
// PullRequestBlockedTools does, bash's file tests as PullRequestBlockedNoticeTools makes them, the info and warn lines
// written straight to this process's stdout and stderr, as lib/core's, and the values handed back in a memory file as
// PullRequestReadTools hands them
[SupportedOSPlatform("linux")]
public sealed class PullRequestRestTools : IPullRequestRestTools
{
    // O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, as bash opens a ">" redirection's file (the child gets a duplicate)
    private const int WRITE_CREATE_TRUNCATE = 0x1 | 0x40 | 0x200 | 0x80000;

    private const int SHELL_MODE = 0x1B6;

    // O_RDONLY | O_CLOEXEC
    private const int READ_ONLY = 0x80000;

    private const int READ_BYTES = 4096;

    private readonly ulong _blockedSignals;
    private readonly PullRequestBlockedTools _checks;
    private readonly PullRequestBlockedNoticeTools _files;
    private readonly PullRequestReadTools _handing;
    private readonly TimeProvider _time;

    public PullRequestRestTools(ulong blockedSignals, TimeProvider time)
    {
        this._time = time;
        this._blockedSignals = blockedSignals;
        this._checks = new(blockedSignals);
        this._files = new(blockedSignals);
        this._handing = new(blockedSignals: blockedSignals, time: time);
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

    public ChildOutput Shell(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ShellIo io
    )
    {
        return ChildProcess.Shell(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals,
            io: io
        );
    }

    public int Pipeline(
        ReadOnlyMemory<byte>? left,
        IReadOnlyList<ReadOnlyMemory<byte>> leftArguments,
        IReadOnlyList<ReadOnlyMemory<byte>> leftEnvironment,
        ReadOnlySpan<byte> right,
        IReadOnlyList<ReadOnlyMemory<byte>> rightArguments,
        IReadOnlyList<ReadOnlyMemory<byte>> rightEnvironment
    )
    {
        return ChildProcess.Pipeline(
            left: left?.ToArray(),
            leftArguments: leftArguments,
            leftEnvironment: leftEnvironment,
            right: right,
            rightArguments: rightArguments,
            rightEnvironment: rightEnvironment,
            blockedSignals: this._blockedSignals
        );
    }

    public int OpenHereString(ReadOnlySpan<byte> content, IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        byte[] directory = HereString.TemporaryDirectory(environment);
        byte[] text = [.. content, (byte)'\n'];

        return HereString.Open(content: text, temporaryDirectory: directory);
    }

    public void Close(int descriptor)
    {
        _ = NativeMethods.Close(descriptor);
    }

    public long Now()
    {
        return this._time.GetUtcNow().ToUnixTimeSeconds();
    }

    public ValueTask PauseAsync(ReadOnlyMemory<byte> seconds, CancellationToken cancellationToken)
    {
        return LocalSteps.PauseAsync(seconds: seconds, timeProvider: this._time, cancellationToken: cancellationToken);
    }

    public byte[]? MakeTemporaryFile(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        return LocalSteps.MakeTemporaryFile(environment: environment, suffix: ".json");
    }

    public void Remove(IReadOnlyList<ReadOnlyMemory<byte>> paths)
    {
        foreach (ReadOnlyMemory<byte> path in paths)
        {
            _ = LocalSteps.Remove(path.Span);
        }
    }

    public bool MakeDirectoryParents(ReadOnlySpan<byte> directory)
    {
        return LocalSteps.MakeDirectoryParents(directory);
    }

    public ValueTask<byte[]> ReadTextAsync(ReadOnlyMemory<byte> path, CancellationToken cancellationToken)
    {
        return LocalSteps.ReadTextAsync(path: path, cancellationToken: cancellationToken);
    }

    public bool IsRegularFile(ReadOnlySpan<byte> path)
    {
        return this._files.IsRegularFile(path);
    }

    public bool Exists(ReadOnlySpan<byte> path)
    {
        return this._files.Exists(path);
    }

    public bool IsWritableDirectory(ReadOnlySpan<byte> path)
    {
        return this._files.IsWritableDirectory(path);
    }

    public byte[]? ReadFirstLine(ReadOnlySpan<byte> path)
    {
        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: READ_ONLY,
            mode: 0,
            error: out _
        );

        if (descriptor < 0)
        {
            return null;
        }

        try
        {
            return FirstLine(descriptor);
        }
        finally
        {
            _ = UnixFiles.CloseDescriptor(descriptor);
        }
    }

    public bool WriteFile(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content)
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
            return false;
        }

        bool written = UnixFiles.WriteAll(descriptor: descriptor, content: content) == 0;
        _ = UnixFiles.CloseDescriptor(descriptor);

        return written;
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

    public int HandBack(ReadOnlySpan<byte> content)
    {
        return this._handing.HandBack(content);
    }

    // The bytes before the first newline, NULs left out, or null when the file holds nothing
    private static byte[]? FirstLine(int descriptor)
    {
        List<byte> line = [];
        byte[] buffer = new byte[READ_BYTES];
        bool any = false;

        while (true)
        {
            int read = UnixFiles.ReadSome(descriptor: descriptor, buffer: buffer, error: out _);

            if (read <= 0)
            {
                return any ? [.. line] : null;
            }

            any = true;
            ReadOnlySpan<byte> chunk = buffer.AsSpan(start: 0, length: read);
            int end = chunk.IndexOf((byte)'\n');
            ReadOnlySpan<byte> kept = end < 0 ? chunk : chunk[..end];

            foreach (byte value in kept)
            {
                if (value != 0)
                {
                    line.Add(value);
                }
            }

            if (end >= 0)
            {
                return [.. line];
            }
        }
    }
}
