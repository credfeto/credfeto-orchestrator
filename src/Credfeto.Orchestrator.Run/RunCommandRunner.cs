using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// run check prints "ready" for arguments run exec would take; run exec puts back the process state the .NET runtime
// changed at start-up (SIGPIPE ignored, the soft open-files limit raised to the hard one) as bash had it, then runs
// oneshot again with execv, so the oneshot it runs gets the arguments, environment, descriptors and process state a
// direct exec gives it (#252). The environment is never read or changed: execv passes environ on as it is.
public sealed class RunCommandRunner
{
    public const int Ready = 0;

    public const int Failure = 1;

    public const int Usage = 2;

    public const int Refused = 3;

    private readonly IProcessImage _process;
    private readonly Func<IReadOnlyList<ReadOnlyMemory<byte>>?> _rawArguments;

    // rawArguments gives the bytes of the process's command line, the program first (/proc/self/cmdline), or null when
    // they cannot be read
    public RunCommandRunner(IProcessImage process, Func<IReadOnlyList<ReadOnlyMemory<byte>>?> rawArguments)
    {
        this._process = process;
        this._rawArguments = rawArguments;
    }

    public static RunCommandRunner CreateDefault(Func<IReadOnlyList<ReadOnlyMemory<byte>>?> rawArguments)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("run execs oneshot, which runs on Linux only");
        }

        return new(process: new ProcessImage(), rawArguments: rawArguments);
    }

    // Nothing is awaited before the exec, so it runs on the caller's thread, with that thread's signal mask
    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        RunCommand? command = RunCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            await error.WriteLineAsync($"run: {problem}".AsMemory(), cancellationToken);

            return Usage;
        }

        IReadOnlyList<ReadOnlyMemory<byte>>? raw = this.Arguments(args);

        if (raw is null)
        {
            await error.WriteLineAsync("run: the command line could not be read".AsMemory(), cancellationToken);

            return Refused;
        }

        ReadOnlyMemory<byte> oneshot = raw[command.Oneshot];
        string? refusal = this.Refusal(command: command, oneshot: oneshot.Span);

        if (refusal is not null)
        {
            await error.WriteLineAsync($"run: {refusal}".AsMemory(), cancellationToken);

            return Refused;
        }

        if (StringComparer.Ordinal.Equals(x: command.Query, y: RunCommandParser.Check))
        {
            await output.WriteAsync("ready\n".AsMemory(), cancellationToken);

            return Ready;
        }

        string failure = this.Exec(command: command, raw: raw, oneshot: oneshot, out int status);
        await error.WriteLineAsync($"run: {failure}".AsMemory(), cancellationToken);

        return status;
    }

    // Returns only when oneshot was not run: why, and the exit status
    private string Exec(
        RunCommand command,
        IReadOnlyList<ReadOnlyMemory<byte>> raw,
        ReadOnlyMemory<byte> oneshot,
        out int status
    )
    {
        string? notRestored = this._process.Restore(
            ignoredSignals: command.IgnoredSignals,
            blockedSignals: command.BlockedSignals,
            openFiles: command.OpenFiles
        );

        if (notRestored is not null)
        {
            status = Refused;

            return notRestored;
        }

        // oneshot's $0 is the path it was run as, then its own arguments
        ReadOnlyMemory<byte>[] arguments = [oneshot, .. raw.Skip(command.Arguments)];
        int errno = this._process.Exec(path: oneshot.Span, arguments: arguments);
        status = Failure;

        return $"{Display(oneshot.Span)} could not be run (errno {errno})";
    }

    private string? Refusal(RunCommand command, ReadOnlySpan<byte> oneshot)
    {
        if (oneshot.Contains((byte)0))
        {
            return "the oneshot path holds a NUL";
        }

        string? cannotRun = this._process.CannotRun(oneshot);

        if (cannotRun is not null)
        {
            return $"{Display(oneshot)}: {cannotRun}";
        }

        ulong? hard = this._process.OpenFilesHardLimit();

        if (hard is null)
        {
            return "the open-files limit cannot be read";
        }

        return command.OpenFiles > hard.Value
            ? $"the open-files limit {command.OpenFiles} is above the hard limit {hard.Value}"
            : null;
    }

    // The raw bytes of args, the last args.Count entries of the command line (before them: the program, and the dll
    // when run by dotnet). null when they cannot be read or do not match args where args are plain ASCII.
    private IReadOnlyList<ReadOnlyMemory<byte>>? Arguments(IReadOnlyList<string> args)
    {
        IReadOnlyList<ReadOnlyMemory<byte>>? all = this._rawArguments();

        if (all is null || all.Count < args.Count)
        {
            return null;
        }

        ReadOnlyMemory<byte>[] own = [.. all.Skip(all.Count - args.Count)];

        for (int i = 0; i < args.Count; ++i)
        {
            if (Ascii.IsValid(args[i]) && !Encoding.ASCII.GetBytes(args[i]).AsSpan().SequenceEqual(own[i].Span))
            {
                return null;
            }
        }

        return own;
    }

    private static string Display(ReadOnlySpan<byte> path)
    {
        return Encoding.UTF8.GetString(path);
    }
}
