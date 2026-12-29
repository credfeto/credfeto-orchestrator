using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The stdin bash gives `while ...; done <<< text` (slice 115 of ~122), made as bash 5's here_document_to_fd makes it:
// a pipe holding the text when it fits the pipe without the write blocking, else a temporary file sh-thd.XXXXXX in
// TMPDIR (a writable directory) or /tmp, written, opened again for reading and unlinked. Its lines are read as `read`
// reads a pipe, a byte at a time, so a command run in the loop finds the rest of the text on its stdin.
[SupportedOSPlatform("linux")]
internal static class HereString
{
    // bash's HEREDOC_PIPESIZE on Linux: the default pipe capacity
    private const int PIPE_BYTES = 65536;

    // O_CLOEXEC; O_RDONLY; O_NONBLOCK
    private const int CLOSE_ON_EXEC = 0x80000;

    private const int READ_ONLY = 0;

    private const int NO_BLOCK = 0x800;

    // F_SETFL and F_GETPIPE_SZ
    private const int SET_STATUS_FLAGS = 4;

    private const int GET_PIPE_SIZE = 1032;

    // EINTR
    private const int INTERRUPTED = 4;

    // W_OK, AT_EACCESS
    private const int WRITABLE = 2;

    private const int EFFECTIVE_IDS = 0x200;

    private const uint FILE_TYPE = 0xF000;

    private const uint DIRECTORY = 0x4000;

    // bash's P_tmpdir
    [SuppressMessage(
        category: "SonarAnalyzer.CSharp",
        checkId: "S5443: Use a directory that is not publicly writable",
        Justification = "bash makes a here-string's temporary file in /tmp when TMPDIR is not a writable directory"
    )]
    private static readonly byte[] SystemTemporary = "/tmp"u8.ToArray();

    // The descriptor to read the text from, or -1 when neither a pipe nor a temporary file could hold it
    public static int Open(ReadOnlySpan<byte> content, ReadOnlySpan<byte> temporaryDirectory)
    {
        return Open(content: content, temporaryDirectory: temporaryDirectory, pipeCapacity: PipeCapacity);
    }

    // pipeCapacity gives how many bytes the new pipe whose write end it is given holds: the kernel's answer
    // (PipeCapacity), or a test's, so a test decides pipe or file without the host's pipe limits
    public static int Open(
        ReadOnlySpan<byte> content,
        ReadOnlySpan<byte> temporaryDirectory,
        Func<int, int> pipeCapacity
    )
    {
        if (content.Length <= PIPE_BYTES)
        {
            int piped = Piped(content: content, pipeCapacity: pipeCapacity);

            if (piped >= 0)
            {
                return piped;
            }
        }

        return Temporary(content: content, directory: temporaryDirectory);
    }

    // TMPDIR of the environment bash's children get, when it names a directory bash may write to, else /tmp
    public static byte[] TemporaryDirectory(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        ReadOnlyMemory<byte>? named = null;

        foreach (ReadOnlyMemory<byte> entry in environment)
        {
            if (entry.Span.StartsWith("TMPDIR="u8))
            {
                named = entry["TMPDIR=".Length..];
            }
        }

        return named is { Length: > 0 } directory && IsWritableDirectory(directory.Span)
            ? directory.ToArray()
            : SystemTemporary;
    }

    // The next line, up to its newline, NULs dropped; null when the text ends before a newline
    public static byte[]? ReadLine(int descriptor)
    {
        List<byte> line = [];
        byte[] one = new byte[1];

        while (true)
        {
            nint read = NativeMethods.Read(descriptor: descriptor, buffer: one, count: 1);

            if (read < 0 && Marshal.GetLastPInvokeError() == INTERRUPTED)
            {
                continue;
            }

            if (read <= 0)
            {
                return null;
            }

            if (one[0] == (byte)'\n')
            {
                return [.. line];
            }

            if (one[0] != 0)
            {
                line.Add(one[0]);
            }
        }
    }

    // F_GETPIPE_SZ of the pipe whose descriptor it is: one page, not 64 KiB, once the user is over
    // /proc/sys/fs/pipe-user-pages-soft
    public static int PipeCapacity(int descriptor)
    {
        return NativeMethods.Control(descriptor: descriptor, command: GET_PIPE_SIZE, argument: 0);
    }

    // A pipe that holds all of content without its write blocking: its read end, or -1 to use a temporary file
    private static int Piped(ReadOnlySpan<byte> content, Func<int, int> pipeCapacity)
    {
        int[] pipe = new int[2];

        if (NativeMethods.Pipe(descriptors: pipe, flags: CLOSE_ON_EXEC) != 0)
        {
            return -1;
        }

        bool written =
            pipeCapacity(pipe[1]) >= content.Length
            && NativeMethods.Control(descriptor: pipe[1], command: SET_STATUS_FLAGS, argument: NO_BLOCK) == 0
            && UnixFiles.WriteAll(descriptor: pipe[1], content: content) == 0;
        _ = NativeMethods.Close(pipe[1]);

        if (written)
        {
            return pipe[0];
        }

        _ = NativeMethods.Close(pipe[0]);

        return -1;
    }

    // sh-thd.XXXXXX made by mkostemp, as bash's sh_mktmpfd made it with mkstemp, written, opened again for reading,
    // then closed and unlinked
    private static int Temporary(ReadOnlySpan<byte> content, ReadOnlySpan<byte> directory)
    {
        byte[] template = [.. directory, .. "/sh-thd.XXXXXX\0"u8];
        int descriptor = NativeMethods.MakeTemporary(template: template, flags: CLOSE_ON_EXEC);

        if (descriptor < 0)
        {
            return -1;
        }

        return Reopened(content: content, path: template.AsSpan(0, template.Length - 1), descriptor: descriptor);
    }

    private static int Reopened(ReadOnlySpan<byte> content, ReadOnlySpan<byte> path, int descriptor)
    {
        int reading =
            UnixFiles.WriteAll(descriptor: descriptor, content: content) == 0
                ? UnixFiles.OpenAt(
                    directory: UnixFiles.WorkingDirectory,
                    path: path,
                    flags: READ_ONLY | CLOSE_ON_EXEC,
                    mode: 0,
                    error: out _
                )
                : -1;
        _ = NativeMethods.Close(descriptor);
        _ = UnixFiles.RemoveAt(directory: UnixFiles.WorkingDirectory, path: path, flags: 0);

        return reading;
    }

    // bash's file_iswdir: a directory, following links, that the effective user may write to
    private static bool IsWritableDirectory(ReadOnlySpan<byte> path)
    {
        return UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path, follow: true, error: out _)
                is { } status
            && (status.Mode & FILE_TYPE) == DIRECTORY
            && UnixFiles.AccessAt(
                directory: UnixFiles.WorkingDirectory,
                path: path,
                access: WRITABLE,
                flags: EFFECTIVE_IDS
            ) == 0;
    }
}
