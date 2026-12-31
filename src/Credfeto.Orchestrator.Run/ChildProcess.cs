using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Credfeto.Orchestrator.Run;

// Runs a command as bash ran it from main and waits for it (posix_spawn, then waitpid): the path bash found, the
// arguments and environment as bytes, the signal mask bash's children got and the descriptors this process has, but
// with bash's redirections: ">/dev/null 2>&1" (both thrown away), "2>/dev/null" (only stderr) or "$(... 2>/dev/null)"
// (stdout read through a pipe, stderr thrown away). The signal dispositions are this process's, which run exec has put
// back as bash had them (ProcessImage.Restore): a signal ignored stays ignored and one caught goes back to the
// default, and under run tick a signal only the runtime ignores (SIGPIPE) goes back to the default too (ChildDefaults).
// The status is the one bash gave: the exit status, 128 and the number of a signal that ended it, 127 when the file
// was not found and 126 when it could not be run. No System.Diagnostics.Process: the runtime then has no SIGCHLD
// handling or pipe reads at work on other threads when run exec replaces itself with oneshot.
[SupportedOSPlatform("linux")]
internal static class ChildProcess
{
    public const int NotFound = 127;

    public const int CannotRun = 126;

    // O_WRONLY | O_CREAT | O_TRUNC, as bash opens the file of a ">" redirection, with mode 0666
    private const int WRITE_CREATE_TRUNCATE = 0x1 | 0x40 | 0x200;

    // O_CLOEXEC, for both ends of a pipe: the child's stdout is a duplicate, which does not close on exec
    private const int CLOSE_ON_EXEC = 0x80000;

    private const uint SHELL_MODE = 438;

    // POSIX_SPAWN_SETSIGMASK and POSIX_SPAWN_SETSIGDEF
    private const short SET_SIGNAL_MASK = 0x08;

    private const short SET_SIGNAL_DEFAULTS = 0x04;

    private const int INPUT = 0;

    // O_RDONLY, as bash opens the file of a "<" redirection
    private const int READ_ONLY = 0;

    private const int OUTPUT = 1;

    private const int ERROR = 2;

    // ENOENT and EINTR
    private const int NO_SUCH_FILE = 2;

    private const int INTERRUPTED = 4;

    // glibc's posix_spawn_file_actions_t is 80 bytes and posix_spawnattr_t 336 on x64 and arm64
    private const int SPAWN_DATA_BYTES = 512;

    private const int SIGSET_WORDS = 16;

    private const int SIGNAL_BITS = 0x7f;

    private const int SIGNALLED = 128;

    private const int READ_BYTES = 65536;

    // SIGINT and SIGQUIT, which bash ignores in the commands of an asynchronous list while job control is off
    private const int INTERRUPT = 2;

    private const int QUIT = 3;

    // glibc's struct sigaction is 152 bytes on x64 and arm64
    private const int SIGACTION_BYTES = 256;

    private static readonly IntPtr SignalIgnore = new(1);

    private static readonly IntPtr SignalError = new(-1);

    // Held while this process ignores SIGINT and SIGQUIT to start a command of an asynchronous list
    private static readonly Lock Interrupts = new();

    private static readonly byte[] Null = "/dev/null\0"u8.ToArray();

    public static int Run(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        bool discardOutput,
        ulong blockedSignals,
        int? input = null
    )
    {
        ShellOutput ownOutput = discardOutput ? ShellOutput.Null : ShellOutput.Inherit;
        ShellErrors ownErrors = discardOutput ? ShellErrors.Output : ShellErrors.Null;
        ShellIo ownIo = input is { } ownInput
            ? ShellIo.FromDescriptor(descriptor: ownInput, output: ownOutput, errors: ownErrors)
            : ShellIo.Of(input: ShellInput.Inherit, output: ownOutput, errors: ownErrors);

        ChildOutput? own = SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: ownIo);

        if (own is not null)
        {
            return own.Status;
        }

        int pid = Spawn(
            path: path,
            arguments: arguments,
            environment: environment,
            redirect: actions =>
                FromInput(actions: actions, input: input) && Redirect(actions: actions, discardOutput: discardOutput),
            blockedSignals: blockedSignals
        );

        return pid < 0 ? -pid : Wait(pid);
    }

    // "$(command 2>/dev/null)": stdout read through a pipe to its end, then the command waited for; stdin this
    // process's
    public static ChildOutput Capture(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        ChildOutput? own = SelfCommands.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            io: ShellIo.ReadQuietly
        );

        return own
            ?? Piped(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                redirect: static (actions, writeEnd) => Captured(actions: actions, writeEnd: writeEnd)
            );
    }

    // "$(command < /dev/null)": stdout read through a pipe to its end, then the command waited for; stdin /dev/null and
    // stderr this process's, as lib/github's _github_read_with_orchestrator_cmd and _discovery_with_orchestrator_cmd
    // ran the tool (slice 115 of ~122)
    public static ChildOutput Read(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        ChildOutput? own = SelfCommands.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            io: ShellIo.ReadFromNull
        );

        return own
            ?? Piped(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                redirect: static (actions, writeEnd) => ReadFromNull(actions: actions, writeEnd: writeEnd)
            );
    }

    // "$(command)" (slice 116 of ~122: work_queue's $(mktemp)): stdout read through a pipe to its end, then the command
    // waited for; stdin and stderr this process's
    public static ChildOutput CaptureAsIs(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        ChildOutput? own = SelfCommands.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            io: ShellIo.Read
        );

        return own
            ?? Piped(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                redirect: static (actions, writeEnd) =>
                    NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: writeEnd, target: OUTPUT) == 0
            );
    }

    // "command < /dev/null" run with its stdout on output (slice 116 of ~122: read_work_queue's
    // `_work_queue_answer ... > "${answer_file}"`, which bash opened before running it): stdin /dev/null and stderr this
    // process's
    public static int RunToOutput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        int output
    )
    {
        ChildOutput? own = SelfCommands.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            io: ShellIo.FromNull,
            outputDescriptor: output
        );

        if (own is not null)
        {
            return own.Status;
        }

        int pid = Spawn(
            path: path,
            arguments: arguments,
            environment: environment,
            redirect: actions =>
                NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: output, target: OUTPUT) == 0
                && NativeMethods.SpawnActionsOpen(
                    actions: actions,
                    descriptor: INPUT,
                    path: Null,
                    flags: READ_ONLY,
                    mode: 0
                ) == 0,
            blockedSignals: blockedSignals
        );

        return pid < 0 ? -pid : Wait(pid);
    }

    // "printf '%s' input | command > file" with the file opened on output (slice 119 of ~126: read_pr_fields' tool call,
    // ORCHESTRATOR_CFWF_MCP_URL=... "${ORCHESTRATOR_CMD}" discovery pr-fields > "${fields_file}"): stdin a pipe the input
    // is written to from another thread while the command runs (a command that ends before reading it all leaves the
    // rest unwritten), stderr this process's; the status bash gave the command
    public static int RunPipedToOutput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ReadOnlyMemory<byte> input,
        int output
    )
    {
        ShellIo ownIo = ShellIo.Piped(bytes: input, output: ShellOutput.Inherit, errors: ShellErrors.Inherit);

        ChildOutput? own = SelfCommands.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            io: ownIo,
            outputDescriptor: output
        );

        if (own is not null)
        {
            return own.Status;
        }

        int[] pipe = new int[2];

        if (NativeMethods.Pipe(descriptors: pipe, flags: CLOSE_ON_EXEC) != 0)
        {
            return CannotRun;
        }

        int pid;

        try
        {
            pid = Spawn(
                path: path,
                arguments: arguments,
                environment: environment,
                redirect: actions =>
                    NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: pipe[0], target: INPUT) == 0
                    && NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: output, target: OUTPUT) == 0,
                blockedSignals: blockedSignals
            );
        }
        finally
        {
            _ = NativeMethods.Close(pipe[0]);
        }

        if (pid < 0)
        {
            _ = NativeMethods.Close(pipe[1]);

            return -pid;
        }

        int writeEnd = pipe[1];
        Thread writer = new(() => WriteThenClose(descriptor: writeEnd, bytes: input)) { IsBackground = true };
        writer.Start();
        int status = Wait(pid);
        writer.Join();

        return status;
    }

    // "command < /dev/null" (slice 120 of ~127: lib/state's _state_tool_write, the state clear and save-invocations
    // calls): stdin /dev/null, stdout and stderr this process's; the status bash gave the command
    public static int RunFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        ChildOutput? own = SelfCommands.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            io: ShellIo.FromNull
        );

        if (own is not null)
        {
            return own.Status;
        }

        int pid = Spawn(
            path: path,
            arguments: arguments,
            environment: environment,
            redirect: static actions => FromNull(actions),
            blockedSignals: blockedSignals
        );

        return pid < 0 ? -pid : Wait(pid);
    }

    // "$(printf '%s' input | command 2>/dev/null)" (slice 121 of ~128: lib/github-status's pr_json_env_block_image_sha,
    // the pull request JSON into the tool's predicate): stdin a pipe the input is written to from another thread while
    // the command runs (a command that ends before reading it all leaves the rest unwritten, as bash's printf got
    // SIGPIPE), stdout read through a pipe to its end and stderr /dev/null; then the command and the writer waited for
    public static ChildOutput ReadFromInputQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ReadOnlyMemory<byte> input
    )
    {
        ShellIo ownIo = ShellIo.Piped(bytes: input, output: ShellOutput.Capture, errors: ShellErrors.Null);

        ChildOutput? own = SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: ownIo);

        return own
            ?? FromInput(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                input: input,
                mode: InputMode.Quiet
            );
    }

    // "$(printf '%s' input | command)" (slice 123 of ~132: lib/github's get_trusted_apps and pr_standoff_verdict, the
    // trusted Apps into jq and the pull request JSON into the tool's pr-standoff): as ReadFromInputQuietly, but stderr
    // this process's
    public static ChildOutput ReadFromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ReadOnlyMemory<byte> input
    )
    {
        ShellIo ownIo = ShellIo.Piped(bytes: input, output: ShellOutput.Capture, errors: ShellErrors.Inherit);

        ChildOutput? own = SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: ownIo);

        return own
            ?? FromInput(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                input: input,
                mode: InputMode.Errors
            );
    }

    // ReadFromInputQuietly in an asynchronous list (slice 122 of ~128: lib/workflow-board's board_item_statuses_page,
    // which fetch_board_item_statuses reads from a process substitution): the command started with SIGINT and SIGQUIT
    // ignored, as bash, with job control off, starts every command of one
    public static ChildOutput ReadFromInputQuietlyAsynchronously(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ReadOnlyMemory<byte> input
    )
    {
        ShellIo ownIo = ShellIo.Piped(bytes: input, output: ShellOutput.Capture, errors: ShellErrors.Null);

        ChildOutput? own = SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: ownIo);

        return own
            ?? FromInput(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                input: input,
                mode: InputMode.QuietAsynchronous
            );
    }

    private static ChildOutput FromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ReadOnlyMemory<byte> input,
        InputMode mode
    )
    {
        int[] inputPipe = new int[2];

        if (NativeMethods.Pipe(descriptors: inputPipe, flags: CLOSE_ON_EXEC) != 0)
        {
            return new(Status: CannotRun, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        int[] outputPipe = new int[2];

        if (NativeMethods.Pipe(descriptors: outputPipe, flags: CLOSE_ON_EXEC) != 0)
        {
            _ = NativeMethods.Close(inputPipe[0]);
            _ = NativeMethods.Close(inputPipe[1]);

            return new(Status: CannotRun, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        int pid;

        try
        {
            pid = SpawnIn(
                asynchronous: mode == InputMode.QuietAsynchronous,
                path: path,
                arguments: arguments,
                environment: environment,
                redirect: actions =>
                    NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: inputPipe[0], target: INPUT) == 0
                    && Output(actions: actions, writeEnd: outputPipe[1], quiet: mode != InputMode.Errors),
                blockedSignals: blockedSignals
            );
        }
        finally
        {
            _ = NativeMethods.Close(inputPipe[0]);
            _ = NativeMethods.Close(outputPipe[1]);
        }

        if (pid < 0)
        {
            _ = NativeMethods.Close(inputPipe[1]);
            _ = NativeMethods.Close(outputPipe[0]);

            return new(Status: -pid, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        int writeEnd = inputPipe[1];
        Thread writer = new(() => WriteThenClose(descriptor: writeEnd, bytes: input)) { IsBackground = true };
        writer.Start();
        byte[] output = ReadToEnd(outputPipe[0]);
        _ = NativeMethods.Close(outputPipe[0]);
        int status = Wait(pid);
        writer.Join();

        return new(Status: status, Started: true, Output: output);
    }

    // A command with the standard files bash gave it (slice 124 of ~128: the rest of main's direct pull-request path,
    // PullRequestRest): stdin this process's, /dev/null, a pipe the bytes are written to from another thread while the
    // command runs, or a descriptor already open; stdout this process's, /dev/null or a pipe read to its end; stderr
    // this process's, /dev/null or the same as stdout; then the command (and the writer) waited for. The input and the
    // command substitution's pipe come first, then the command's own redirections, as bash applies them
    public static ChildOutput Shell(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ShellIo io
    )
    {
        ChildOutput? own = SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: io);

        if (own is not null)
        {
            return own;
        }

        int[]? inputPipe = io.Input == ShellInput.Bytes ? OpenPipe() : null;

        if (io.Input == ShellInput.Bytes && inputPipe is null)
        {
            return new(Status: CannotRun, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        int[]? outputPipe = io.Output == ShellOutput.Capture ? OpenPipe() : null;

        if (io.Output == ShellOutput.Capture && outputPipe is null)
        {
            CloseBoth(inputPipe);

            return new(Status: CannotRun, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        int pid;

        try
        {
            int inputRead = inputPipe?[0] ?? -1;
            int outputWrite = outputPipe?[1] ?? -1;
            pid = SpawnIn(
                asynchronous: io.Asynchronous,
                path: path,
                arguments: arguments,
                environment: environment,
                redirect: actions =>
                    ShellRedirections(actions: actions, io: io, inputRead: inputRead, outputWrite: outputWrite),
                blockedSignals: blockedSignals
            );
        }
        finally
        {
            CloseOne(pipe: inputPipe, end: 0);
            CloseOne(pipe: outputPipe, end: 1);
        }

        if (pid < 0)
        {
            CloseOne(pipe: inputPipe, end: 1);
            CloseOne(pipe: outputPipe, end: 0);

            return new(Status: -pid, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        return Finish(pid: pid, io: io, inputPipe: inputPipe, outputPipe: outputPipe);
    }

    // Shell's writer started, its output read to the end, then the command and the writer waited for
    private static ChildOutput Finish(int pid, ShellIo io, int[]? inputPipe, int[]? outputPipe)
    {
        Thread? writer = null;

        if (inputPipe is not null)
        {
            int writeEnd = inputPipe[1];
            ReadOnlyMemory<byte> bytes = io.Bytes;
            writer = new(() => WriteThenClose(descriptor: writeEnd, bytes: bytes)) { IsBackground = true };
            writer.Start();
        }

        byte[] output = outputPipe is null ? [] : ReadToEnd(outputPipe[0]);
        CloseOne(pipe: outputPipe, end: 0);
        int status = Wait(pid);
        writer?.Join();

        return new(Status: status, Started: true, Output: output);
    }

    private static int[]? OpenPipe()
    {
        int[] pipe = new int[2];

        return NativeMethods.Pipe(descriptors: pipe, flags: CLOSE_ON_EXEC) == 0 ? pipe : null;
    }

    private static void CloseOne(int[]? pipe, int end)
    {
        if (pipe is not null)
        {
            _ = NativeMethods.Close(pipe[end]);
        }
    }

    private static void CloseBoth(int[]? pipe)
    {
        CloseOne(pipe: pipe, end: 0);
        CloseOne(pipe: pipe, end: 1);
    }

    // Shell's file actions: the input and the substitution's pipe, then the command's own redirections
    private static bool ShellRedirections(IntPtr actions, ShellIo io, int inputRead, int outputWrite)
    {
        bool input = io.Input switch
        {
            ShellInput.Bytes => NativeMethods.SpawnActionsDuplicate(
                actions: actions,
                descriptor: inputRead,
                target: INPUT
            ) == 0,
            ShellInput.Descriptor => NativeMethods.SpawnActionsDuplicate(
                actions: actions,
                descriptor: io.Descriptor,
                target: INPUT
            ) == 0,
            ShellInput.Null => FromNull(actions),
            _ => true,
        };

        bool output = io.Output switch
        {
            ShellOutput.Capture => NativeMethods.SpawnActionsDuplicate(
                actions: actions,
                descriptor: outputWrite,
                target: OUTPUT
            ) == 0,
            ShellOutput.Null => DiscardOutput(actions),
            ShellOutput.File => OpenFor(actions: actions, descriptor: OUTPUT, path: io.OutputFile),
            _ => true,
        };

        return input && output && ShellErrorRedirection(actions: actions, io: io);
    }

    private static bool ShellErrorRedirection(IntPtr actions, ShellIo io)
    {
        return io.Errors switch
        {
            ShellErrors.Null => DiscardErrors(actions),
            ShellErrors.File => OpenFor(actions: actions, descriptor: ERROR, path: io.ErrorsFile),
            ShellErrors.Output => NativeMethods.SpawnActionsDuplicate(
                actions: actions,
                descriptor: OUTPUT,
                target: ERROR
            ) == 0,
            _ => true,
        };
    }

    // "> file" or "2> file": the descriptor opened on the NUL-terminated path, created or truncated
    private static bool OpenFor(IntPtr actions, int descriptor, ReadOnlyMemory<byte> path)
    {
        return NativeMethods.SpawnActionsOpen(
                actions: actions,
                descriptor: descriptor,
                path: path.ToArray(),
                flags: WRITE_CREATE_TRUNCATE,
                mode: SHELL_MODE
            ) == 0;
    }

    // "> /dev/null": stdout opened on it
    private static bool DiscardOutput(IntPtr actions)
    {
        return NativeMethods.SpawnActionsOpen(
                actions: actions,
                descriptor: OUTPUT,
                path: Null,
                flags: WRITE_CREATE_TRUNCATE,
                mode: SHELL_MODE
            ) == 0;
    }

    // "$(command < /dev/null 2> /dev/null)" (slice 121 of ~128: lib/podman's _podman_tool_answers quiet): stdout read
    // through a pipe to its end, then the command waited for; stdin and stderr /dev/null
    public static ChildOutput ReadQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        ChildOutput? own = SelfCommands.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            io: ShellIo.ReadFromNullQuietly
        );

        return own
            ?? Piped(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                redirect: static (actions, writeEnd) =>
                    ReadFromNull(actions: actions, writeEnd: writeEnd) && DiscardErrors(actions)
            );
    }

    // "$(command <<< text 2>/dev/null)" with the here-string already open on input (slice 122 of ~128: lib/discord's
    // _discord_text_from_tool reads run with their caller's 2>/dev/null): stdin that descriptor, stdout read through a
    // pipe to its end, then the command waited for; stderr /dev/null
    public static ChildOutput ReadFromDescriptorQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        int input
    )
    {
        ShellIo ownIo = ShellIo.FromDescriptor(
            descriptor: input,
            output: ShellOutput.Capture,
            errors: ShellErrors.Null
        );

        ChildOutput? own = SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: ownIo);

        return own
            ?? Piped(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                redirect: (actions, writeEnd) =>
                    NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: input, target: INPUT) == 0
                    && Captured(actions: actions, writeEnd: writeEnd)
            );
    }

    // Writes the bytes, stopping at the first failure (a reader that has gone: SIGPIPE is ignored in this process), then
    // closes the descriptor
    private static void WriteThenClose(int descriptor, ReadOnlyMemory<byte> bytes)
    {
        byte[] all = bytes.ToArray();
        int done = 0;

        while (done < all.Length)
        {
            byte[] rest = all[done..];
            nint written = NativeMethods.Write(descriptor: descriptor, buffer: rest, count: rest.Length);

            if (written < 0)
            {
                if (Marshal.GetLastPInvokeError() == INTERRUPTED)
                {
                    continue;
                }

                break;
            }

            done += (int)written;
        }

        _ = NativeMethods.Close(descriptor);
    }

    // stdout through a pipe whose write end redirect places, read to its end, then the command waited for
    private static ChildOutput Piped(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        Func<IntPtr, int, bool> redirect
    )
    {
        int[] pipe = new int[2];

        if (NativeMethods.Pipe(descriptors: pipe, flags: CLOSE_ON_EXEC) != 0)
        {
            return new(Status: CannotRun, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        int pid;

        try
        {
            pid = Spawn(
                path: path,
                arguments: arguments,
                environment: environment,
                redirect: actions => redirect(actions, pipe[1]),
                blockedSignals: blockedSignals
            );
        }
        finally
        {
            _ = NativeMethods.Close(pipe[1]);
        }

        if (pid < 0)
        {
            _ = NativeMethods.Close(pipe[0]);

            return new(Status: -pid, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        byte[] output = ReadToEnd(pipe[0]);
        _ = NativeMethods.Close(pipe[0]);

        return new(Status: Wait(pid), Started: true, Output: output);
    }

    // A command with no redirection (resolve_gh_me's sleep): this process's stdin, stdout and stderr
    public static int RunAsIs(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        ChildOutput? own = SelfCommands.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            io: ShellIo.AsIs
        );

        if (own is not null)
        {
            return own.Status;
        }

        int pid = Spawn(
            path: path,
            arguments: arguments,
            environment: environment,
            redirect: static _ => true,
            blockedSignals: blockedSignals
        );

        return pid < 0 ? -pid : Wait(pid);
    }

    // Spawn, as a command of an asynchronous list or not
    private static int SpawnIn(
        bool asynchronous,
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        Func<IntPtr, bool> redirect,
        ulong blockedSignals
    )
    {
        return asynchronous
            ? SpawnIgnoringInterrupts(
                path: path,
                arguments: arguments,
                environment: environment,
                redirect: redirect,
                blockedSignals: blockedSignals
            )
            : Spawn(
                path: path,
                arguments: arguments,
                environment: environment,
                redirect: redirect,
                blockedSignals: blockedSignals
            );
    }

    // Spawn with SIGINT and SIGQUIT ignored in the child: posix_spawn can only set a signal back to the default, and one
    // this process ignores stays ignored through the exec, so this process ignores both just while the command starts,
    // then gives them back the actions they had (a SIGINT or SIGQUIT sent to this process in that moment is not acted on)
    private static int SpawnIgnoringInterrupts(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        Func<IntPtr, bool> redirect,
        ulong blockedSignals
    )
    {
        IntPtr interrupt = Marshal.AllocHGlobal(SIGACTION_BYTES);
        IntPtr quit = Marshal.AllocHGlobal(SIGACTION_BYTES);

        try
        {
            lock (Interrupts)
            {
                bool saved =
                    NativeMethods.SignalActionAt(signal: INTERRUPT, action: IntPtr.Zero, previous: interrupt) == 0
                    && NativeMethods.SignalActionAt(signal: QUIT, action: IntPtr.Zero, previous: quit) == 0;

                if (!saved)
                {
                    return -CannotRun;
                }

                try
                {
                    bool ignored =
                        NativeMethods.Signal(signal: INTERRUPT, handler: SignalIgnore) != SignalError
                        && NativeMethods.Signal(signal: QUIT, handler: SignalIgnore) != SignalError;

                    return ignored
                        ? Spawn(
                            path: path,
                            arguments: arguments,
                            environment: environment,
                            redirect: redirect,
                            blockedSignals: blockedSignals
                        )
                        : -CannotRun;
                }
                finally
                {
                    _ = NativeMethods.SignalActionAt(signal: INTERRUPT, action: interrupt, previous: IntPtr.Zero);
                    _ = NativeMethods.SignalActionAt(signal: QUIT, action: quit, previous: IntPtr.Zero);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(interrupt);
            Marshal.FreeHGlobal(quit);
        }
    }

    // The child's pid, or the status bash gave a command it could not start, negated
    private static int Spawn(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        Func<IntPtr, bool> redirect,
        ulong blockedSignals
    )
    {
        byte[] file = Terminated(path);
        IntPtr actions = Marshal.AllocHGlobal(SPAWN_DATA_BYTES);
        IntPtr attributes = Marshal.AllocHGlobal(SPAWN_DATA_BYTES);
        IntPtr[] argv = Pointers(arguments);
        IntPtr[] envp = Pointers(environment);

        try
        {
            if (NativeMethods.SpawnActionsInit(actions) != 0)
            {
                return -CannotRun;
            }

            try
            {
                return redirect(actions)
                    ? WithAttributes(
                        file: file,
                        actions: actions,
                        attributes: attributes,
                        argv: argv,
                        envp: envp,
                        blockedSignals: blockedSignals
                    )
                    : -CannotRun;
            }
            finally
            {
                _ = NativeMethods.SpawnActionsDestroy(actions);
            }
        }
        finally
        {
            Free(argv);
            Free(envp);
            Marshal.FreeHGlobal(attributes);
            Marshal.FreeHGlobal(actions);
        }
    }

    private static int WithAttributes(
        byte[] file,
        IntPtr actions,
        IntPtr attributes,
        IntPtr[] argv,
        IntPtr[] envp,
        ulong blockedSignals
    )
    {
        if (NativeMethods.SpawnAttributesInit(attributes) != 0)
        {
            return -CannotRun;
        }

        try
        {
            if (!Mask(attributes, blockedSignals))
            {
                return -CannotRun;
            }

            int error = NativeMethods.Spawn(
                pid: out int pid,
                path: file,
                actions: actions,
                attributes: attributes,
                arguments: argv,
                environment: envp
            );

            if (error != 0)
            {
                return error == NO_SUCH_FILE ? -NotFound : -CannotRun;
            }

            return pid;
        }
        finally
        {
            _ = NativeMethods.SpawnAttributesDestroy(attributes);
        }
    }

    // The redirection of the loop the command runs in (`while ...; done <<< text`): stdin that descriptor, before the
    // command's own redirections, as bash applied the loop's first
    private static bool FromInput(IntPtr actions, int? input)
    {
        return input is not { } descriptor
            || NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: descriptor, target: INPUT) == 0;
    }

    // "< /dev/null": stdin opened on it
    private static bool FromNull(IntPtr actions)
    {
        return NativeMethods.SpawnActionsOpen(
                actions: actions,
                descriptor: INPUT,
                path: Null,
                flags: READ_ONLY,
                mode: 0
            ) == 0;
    }

    // ">/dev/null 2>&1": stdout opened on /dev/null and stderr made the same; "2>/dev/null": stderr opened on it
    private static bool Redirect(IntPtr actions, bool discardOutput)
    {
        if (!discardOutput)
        {
            return DiscardErrors(actions);
        }

        return NativeMethods.SpawnActionsOpen(
                actions: actions,
                descriptor: OUTPUT,
                path: Null,
                flags: WRITE_CREATE_TRUNCATE,
                mode: SHELL_MODE
            ) == 0
            && NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: OUTPUT, target: ERROR) == 0;
    }

    // "$(... 2>/dev/null)": stdout the pipe's write end, then stderr opened on /dev/null, as bash applies them
    private static bool Captured(IntPtr actions, int writeEnd)
    {
        return NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: writeEnd, target: OUTPUT) == 0
            && DiscardErrors(actions);
    }

    // stdout the pipe's write end, and stderr /dev/null when quiet, else this process's
    private static bool Output(IntPtr actions, int writeEnd, bool quiet)
    {
        return quiet
            ? Captured(actions: actions, writeEnd: writeEnd)
            : NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: writeEnd, target: OUTPUT) == 0;
    }

    // "$(... < /dev/null)": stdout the pipe's write end, then stdin opened on /dev/null
    private static bool ReadFromNull(IntPtr actions, int writeEnd)
    {
        return NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: writeEnd, target: OUTPUT) == 0
            && NativeMethods.SpawnActionsOpen(
                actions: actions,
                descriptor: INPUT,
                path: Null,
                flags: READ_ONLY,
                mode: 0
            ) == 0;
    }

    private static bool DiscardErrors(IntPtr actions)
    {
        return NativeMethods.SpawnActionsOpen(
                actions: actions,
                descriptor: ERROR,
                path: Null,
                flags: WRITE_CREATE_TRUNCATE,
                mode: SHELL_MODE
            ) == 0;
    }

    // The child's signal mask, and the signals ChildDefaults names set back to their default action in it
    private static bool Mask(IntPtr attributes, ulong blockedSignals)
    {
        ulong[] set = new ulong[SIGSET_WORDS];
        set[0] = blockedSignals;
        ulong defaults = ChildDefaults.DefaultSignals;

        if (NativeMethods.SpawnAttributesSignalMask(attributes: attributes, set: set) != 0)
        {
            return false;
        }

        if (defaults == 0)
        {
            return NativeMethods.SpawnAttributesFlags(attributes: attributes, flags: SET_SIGNAL_MASK) == 0;
        }

        ulong[] defaultSet = new ulong[SIGSET_WORDS];
        defaultSet[0] = defaults;

        return NativeMethods.SpawnAttributesSignalDefaults(attributes: attributes, set: defaultSet) == 0
            && NativeMethods.SpawnAttributesFlags(attributes: attributes, flags: SET_SIGNAL_MASK | SET_SIGNAL_DEFAULTS)
                == 0;
    }

    // Everything the pipe (or file, slice 119 of ~126) gives until its end, a read interrupted by a signal tried again
    internal static byte[] ReadToEnd(int readEnd)
    {
        ArrayBufferWriter<byte> output = new();
        byte[] buffer = new byte[READ_BYTES];

        while (true)
        {
            nint read = NativeMethods.Read(descriptor: readEnd, buffer: buffer, count: buffer.Length);

            if (read > 0)
            {
                buffer.AsSpan(start: 0, length: (int)read).CopyTo(output.GetSpan((int)read));
                output.Advance((int)read);

                continue;
            }

            if (read < 0 && Marshal.GetLastPInvokeError() == INTERRUPTED)
            {
                continue;
            }

            return output.WrittenSpan.ToArray();
        }
    }

    private static int Wait(int pid)
    {
        while (true)
        {
            if (NativeMethods.WaitForChild(pid: pid, status: out int status, options: 0) == pid)
            {
                int signal = status & SIGNAL_BITS;

                return signal == 0 ? (status >> 8) & 0xff : SIGNALLED + signal;
            }

            if (Marshal.GetLastPInvokeError() != INTERRUPTED)
            {
                return CannotRun;
            }
        }
    }

    private static IntPtr[] Pointers(IReadOnlyList<ReadOnlyMemory<byte>> texts)
    {
        IntPtr[] pointers = new IntPtr[texts.Count + 1];

        for (int i = 0; i < texts.Count; ++i)
        {
            byte[] text = Terminated(texts[i].Span);
            pointers[i] = Marshal.AllocHGlobal(text.Length);
            Marshal.Copy(source: text, startIndex: 0, destination: pointers[i], length: text.Length);
        }

        return pointers;
    }

    private static void Free(IntPtr[] pointers)
    {
        foreach (IntPtr pointer in pointers)
        {
            if (pointer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(pointer);
            }
        }
    }

    private static byte[] Terminated(ReadOnlySpan<byte> text)
    {
        byte[] terminated = new byte[text.Length + 1];
        text.CopyTo(terminated);

        return terminated;
    }
}
