using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The tool's own commands the tick's steps call run in the tick's process (slice 134 of 140 of #252; slice 138 of 140,
// part 2, made the calls direct): ToolProcess asks here, and ChildProcess, which only starts processes, never does.
// While run tick runs (Use), a call whose program is this process's own executable and whose command starts no process
// of its own (ISelfTool.Runs) runs that command in this process with the standard files the child would have had
// (bash's redirections: a pipe read to its end, /dev/null, this process's own, a descriptor already open or a file
// opened for it) and the child's environment, and answers what the child would have: its status and, for "$(...)", its
// stdout. Anything else (another program, a replaced tool, the run verbs, a process outside run tick) answers null,
// and ToolProcess starts it with ChildProcess
[SupportedOSPlatform("linux")]
public static class SelfCommands
{
    // The status a child ended by the tick's shutdown (SIGTERM) would have had: 128 + 15
    private const int STOPPED = 143;

    private static readonly AsyncLocal<Scope?> Current = new();

    // From here on in this flow (run tick's), the tool's own commands run in this process; null leaves them children
    public static void Use(ISelfTool? self, CancellationToken cancellationToken)
    {
        Use(self: self, isOwnExecutable: SelfToolRun.IsOwnExecutable, cancellationToken: cancellationToken);
    }

    // As Use, with the test of whether a program is this process's own executable given (the tests' and the proof's
    // tool is not the process running them)
    internal static void Use(ISelfTool? self, Func<string, bool> isOwnExecutable, CancellationToken cancellationToken)
    {
        Current.Value = self is null ? null : new(self, isOwnExecutable, cancellationToken);
    }

    // The command run in this process, when it is one of the tool's own: its status, and its stdout when io captures
    // it; null when it is to be started as a child. outputDescriptor, when not -1, is an open descriptor stdout goes to
    internal static ChildOutput? Run(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ShellIo io,
        int outputDescriptor = -1
    )
    {
        if (Current.Value is not { } scope || arguments.Count == 0)
        {
            return null;
        }

        IReadOnlyList<string> words = [.. arguments.Skip(1).Select(static word => Encoding.UTF8.GetString(word.Span))];

        bool own = scope.Self.Runs(words) && scope.IsOwnExecutable(Encoding.UTF8.GetString(path));

        return own
            ? Wait(
                new(Scope: scope, Words: words, Environment: environment, Io: io, OutputDescriptor: outputDescriptor)
            )
            : null;
    }

    // run tick's steps call the tool from code that waits for the child, so the command runs to its end on the thread
    // pool while this thread waits for it, as it waited for the child
    private static ChildOutput? Wait(OwnCall call)
    {
        OwnResult result = new();
        _ = Task.Run(
            function: () => RunToEndAsync(call: call, result: result),
            cancellationToken: CancellationToken.None
        );
        result.WaitForEnd();
        result.Failure?.Throw();

        return result.Output;
    }

    private static async Task RunToEndAsync(OwnCall call, OwnResult result)
    {
        try
        {
            using OwnFiles files = new(io: call.Io, outputDescriptor: call.OutputDescriptor);

            // A redirection's file that cannot be opened is left to the child's start, which fails as bash's did
            // before the command ran, so nothing runs either way
            if (!files.Opened)
            {
                return;
            }

            int status = await RunInAsync(call: call, files: files);
            result.Output = new(Status: status, Started: true, Output: files.Collected());
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result.Failure = ExceptionDispatchInfo.Capture(exception);
        }
        finally
        {
            result.End();
        }
    }

    private static async ValueTask<int> RunInAsync(OwnCall call, OwnFiles files)
    {
        try
        {
            return await SelfToolRun.RunWithAsync(
                self: call.Scope.Self,
                arguments: call.Words,
                io: files.Io(call.Environment),
                cancellationToken: call.Scope.CancellationToken
            );
        }
        catch (OperationCanceledException)
        {
            return STOPPED;
        }
    }

    [DebuggerDisplay("CancellationToken={CancellationToken}")]
    private sealed record Scope(
        ISelfTool Self,
        Func<string, bool> IsOwnExecutable,
        CancellationToken CancellationToken
    );

    [DebuggerDisplay("Words={Words.Count}")]
    private sealed record OwnCall(
        Scope Scope,
        IReadOnlyList<string> Words,
        IReadOnlyList<ReadOnlyMemory<byte>> Environment,
        ShellIo Io,
        int OutputDescriptor
    );

    // What the command answered, and the end of its run, which the waiting thread waits for
    private sealed class OwnResult
    {
        private readonly object _gate = new();
        private bool _ended;

        public ChildOutput? Output { get; set; }

        public ExceptionDispatchInfo? Failure { get; set; }

        public void End()
        {
            lock (this._gate)
            {
                this._ended = true;
                Monitor.PulseAll(this._gate);
            }
        }

        public void WaitForEnd()
        {
            lock (this._gate)
            {
                while (!this._ended)
                {
                    _ = Monitor.Wait(this._gate);
                }
            }
        }
    }
}
