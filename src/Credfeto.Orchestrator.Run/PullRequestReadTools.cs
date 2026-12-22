using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using Credfeto.Orchestrator.Config;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// PullRequestRead's commands, run as the child oneshot's bash ran them (slice 119 of ~126 of #252): posix_spawn with
// bash's redirections (ChildProcess) and the signal mask bash's children got (run's --blocked-signals); the
// pull request handed back in a memory file (memfd, close-on-exec), which the child opens through /proc/<this pid>/fd
[SupportedOSPlatform("linux")]
public sealed class PullRequestReadTools : IPullRequestReadTools
{
    // O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, as bash opens a ">" redirection's file (the child gets a duplicate),
    // with mode 0666
    private const int WRITE_TRUNCATE = 0x1 | 0x40 | 0x200 | 0x80000;

    private const int NEW_FILE_MODE = 0x1B6;

    // bash's status for a command whose redirection failed
    private const int REDIRECTION_FAILED = 1;

    private const uint MEMORY_FILE_CLOSE_ON_EXEC = 1;

    private const int INTERRUPTED = 4;

    private const int RUN = 1;

    // O_RDONLY | O_CLOEXEC
    private const int READ_CLOSE_ON_EXEC = 0x80000;

    private static readonly byte[] MemoryFileName = "pr-read\0"u8.ToArray();

    private readonly ulong _blockedSignals;
    private int _handedBack = -1;

    public PullRequestReadTools(ulong blockedSignals)
    {
        this._blockedSignals = blockedSignals;
    }

    public bool SameWorkingDirectory(int child)
    {
        ShellFileStatus? own = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: "/proc/self/cwd"u8,
            follow: true,
            error: out _
        );
        ShellFileStatus? theirs = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: Encoding.ASCII.GetBytes("/proc/" + child.ToString(CultureInfo.InvariantCulture) + "/cwd"),
            follow: true,
            error: out _
        );

        return own is { } a && theirs is { } b && a.IsSameFile(b);
    }

    public byte[]? Find(IReadOnlyList<string> directories, string name)
    {
        return RequiredTools.Find(directories: directories, name: name);
    }

    public bool CanRun(ReadOnlySpan<byte> path)
    {
        ShellFileStatus? status = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            follow: true,
            error: out _
        );

        return status is { IsRegularFile: true } && NativeMethods.Access(path: Terminated(path), mode: RUN) == 0;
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

    public ChildOutput CaptureAsIs(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        return ChildProcess.CaptureAsIs(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals
        );
    }

    public int RunPipedToFile(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input,
        ReadOnlySpan<byte> file
    )
    {
        int output = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: file,
            flags: WRITE_TRUNCATE,
            mode: NEW_FILE_MODE,
            error: out _
        );

        if (output < 0)
        {
            return REDIRECTION_FAILED;
        }

        try
        {
            return ChildProcess.RunPipedToOutput(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: this._blockedSignals,
                input: input,
                output: output
            );
        }
        finally
        {
            _ = NativeMethods.Close(output);
        }
    }

    public byte[]? ReadAll(ReadOnlySpan<byte> file)
    {
        int input = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: file,
            flags: READ_CLOSE_ON_EXEC,
            mode: 0,
            error: out _
        );

        if (input < 0)
        {
            return null;
        }

        try
        {
            return ChildProcess.ReadToEnd(input);
        }
        finally
        {
            _ = NativeMethods.Close(input);
        }
    }

    public int RunAsIs(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        return ChildProcess.RunAsIs(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals
        );
    }

    public int HandBack(ReadOnlySpan<byte> content)
    {
        int previous = Interlocked.Exchange(location1: ref this._handedBack, value: -1);

        if (previous >= 0)
        {
            _ = NativeMethods.Close(previous);
        }

        int descriptor = NativeMethods.MemoryFile(name: MemoryFileName, flags: MEMORY_FILE_CLOSE_ON_EXEC);

        if (descriptor < 0)
        {
            return -1;
        }

        if (!WriteAll(descriptor: descriptor, bytes: content.ToArray()))
        {
            _ = NativeMethods.Close(descriptor);

            return -1;
        }

        this._handedBack = descriptor;

        return descriptor;
    }

    internal static bool WriteAll(int descriptor, byte[] bytes)
    {
        int done = 0;

        while (done < bytes.Length)
        {
            byte[] rest = bytes[done..];
            nint written = NativeMethods.Write(descriptor: descriptor, buffer: rest, count: rest.Length);

            if (written < 0)
            {
                if (Marshal.GetLastPInvokeError() == INTERRUPTED)
                {
                    continue;
                }

                return false;
            }

            done += (int)written;
        }

        return true;
    }

    private static byte[] Terminated(ReadOnlySpan<byte> text)
    {
        byte[] terminated = new byte[text.Length + 1];
        text.CopyTo(terminated);

        return terminated;
    }
}
