using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The tool's own commands run in this process (slice 133 of 140 of #252): when the tool a step would run is this
// process's own executable, the step runs the command in this process with the stdin, stdout, stderr and environment
// the child would have had, and answers what the child would have: its stdout and the status bash would have given it
[SupportedOSPlatform("linux")]
public static class SelfToolRun
{
    // AT_FDCWD: a relative path is looked up from the working directory
    private const int WORKING_DIRECTORY = -100;

    // The status bash gives a .NET process an unhandled exception ends: SIGABRT's 128 + 6
    private const int ABORTED = 134;

    // An exit status is its low 8 bits
    private const int STATUS_BITS = 0xFF;

    private const string OWN_EXECUTABLE = "/proc/self/exe";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // Whether the file at path, following links, is this process's own executable: the same inode on the same device.
    // A tool replaced since this process started (a new file at the path) is not
    public static bool IsOwnExecutable(string path)
    {
        ShellFileStatus? tool = UnixFiles.StatusAt(
            directory: WORKING_DIRECTORY,
            path: Encoding.UTF8.GetBytes(path),
            follow: true,
            error: out _
        );

        if (tool is not { } file)
        {
            return false;
        }

        ShellFileStatus? own = UnixFiles.StatusAt(
            directory: WORKING_DIRECTORY,
            path: Encoding.UTF8.GetBytes(OWN_EXECUTABLE),
            follow: true,
            error: out _
        );

        return own is { } self
            && self.Inode == file.Inode
            && self.DeviceMajor == file.DeviceMajor
            && self.DeviceMinor == file.DeviceMinor;
    }

    // A variable as the child's getenv would read it from its environment block: the value of the first NAME=value
    // entry for the name, null when there is none
    public static Func<string, string?> Variables(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        Dictionary<string, string> values = [with(StringComparer.Ordinal)];

        foreach (ReadOnlyMemory<byte> entry in environment)
        {
            ReadOnlySpan<byte> text = entry.Span;
            int equals = text.IndexOf((byte)'=');

            if (equals <= 0)
            {
                continue;
            }

            _ = values.TryAdd(
                key: Encoding.UTF8.GetString(text[..equals]),
                value: Encoding.UTF8.GetString(text[(equals + 1)..])
            );
        }

        return name => values.GetValueOrDefault(name);
    }

    // The command run in this process: stdin the input's bytes, stdout collected, stderr as errors says, the variables
    // those of the environment block. An exception the command did not handle is reported on stderr, as the runtime
    // reports one that ends a process, with the status bash would have given that process
    public static async ValueTask<ChildOutput> RunAsync(
        ISelfTool self,
        IReadOnlyList<string> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input,
        SelfToolErrors errors,
        TextWriter ownError,
        CancellationToken cancellationToken
    )
    {
        await using MemoryStream collected = new();

        // A program the command starts copies its stdout and stderr in at the same time, so every write is serialised
        await using Stream output = Stream.Synchronized(collected);

        if (errors != SelfToolErrors.Output)
        {
            TextWriter error = errors == SelfToolErrors.Discarded ? TextWriter.Null : ownError;
            await using Stream errorBytes = errors == SelfToolErrors.Discarded ? Stream.Null : OwnErrors();

            return await CollectedAsync(
                run: new(self, arguments, environment, input, collected, output, error, errorBytes),
                cancellationToken: cancellationToken
            );
        }

        await using StreamWriter merged = new(stream: output, encoding: Utf8, leaveOpen: true) { AutoFlush = true };

        return await CollectedAsync(
            run: new(self, arguments, environment, input, collected, output, merged, output),
            cancellationToken: cancellationToken
        );
    }

    private static async ValueTask<ChildOutput> CollectedAsync(OwnRun run, CancellationToken cancellationToken)
    {
        int status = await RunWithAsync(
            self: run.Self,
            arguments: run.Arguments,
            io: new(
                Input: run.Input,
                Output: run.Output,
                Error: run.Error,
                Errors: run.Errors,
                Variable: Variables(run.Environment),
                Environment: run.Environment
            ),
            cancellationToken: cancellationToken
        );

        return new(Status: status, Started: true, Output: run.Collected.ToArray());
    }

    // The command run in this process with the standard files io gives it: the status bash would have given the
    // child, an exception the command did not handle reported on its stderr as the runtime reports one that ends a
    // process (slice 134 of 140: SelfCommands runs the other steps' tool calls with it)
    public static async ValueTask<int> RunWithAsync(
        ISelfTool self,
        IReadOnlyList<string> arguments,
        SelfToolIo io,
        CancellationToken cancellationToken
    )
    {
        int status;

        try
        {
            status = await self.RunAsync(arguments: arguments, io: io, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await io.Error.WriteAsync(
                buffer: ("Unhandled exception. " + exception + "\n").AsMemory(),
                cancellationToken: CancellationToken.None
            );
            status = ABORTED;
        }

        await io.Error.FlushAsync(CancellationToken.None);
        await io.Errors.FlushAsync(CancellationToken.None);

        return status & STATUS_BITS;
    }

    [DebuggerDisplay("Arguments={Arguments.Count}")]
    private sealed record OwnRun(
        ISelfTool Self,
        IReadOnlyList<string> Arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> Environment,
        ReadOnlyMemory<byte> Input,
        MemoryStream Collected,
        Stream Output,
        TextWriter Error,
        Stream Errors
    );

    // This process's stderr as bytes, for a program the command starts while its stderr is this process's
    private static Stream OwnErrors()
    {
        return Console.OpenStandardError();
    }
}
