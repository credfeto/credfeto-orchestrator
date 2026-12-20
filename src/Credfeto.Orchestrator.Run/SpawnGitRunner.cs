using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.Run;

// git for the start-up checks, run as ChildProcess runs a command (posix_spawn, then waitpid) rather than through
// System.Diagnostics.Process: stdout captured, stderr thrown away (2>/dev/null), stdin this process's, the environment and
// signal mask given. With no Process, run exec has no SIGCHLD handling or pipe reads of the
// runtime's still at work on other threads when it replaces itself with oneshot.
[SupportedOSPlatform("linux")]
public sealed class SpawnGitRunner : IGitRunner
{
    private readonly ulong _blockedSignals;
    private readonly IReadOnlyList<ReadOnlyMemory<byte>> _environment;
    private readonly ReadOnlyMemory<byte>? _path;

    // path is git's, found as bash finds it; null when it was not found, so every run fails as a git that cannot be
    // started fails
    public SpawnGitRunner(
        ReadOnlyMemory<byte>? path,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        this._path = path;
        this._environment = environment;
        this._blockedSignals = blockedSignals;
    }

    public ValueTask<GitResult> RunAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        return this.SpawnAsync(repository: repository, arguments: arguments, cancellationToken: cancellationToken);
    }

    // Not needed by the start-up checks' git queries (rev-parse, commits-behind), which pass every value as an argument:
    // writing to a pipe git may close would take SIGPIPE's default, which run exec has put back as bash had it
    public ValueTask<GitResult> RunWithInputAsync(
        string repository,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> input,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException("git input is not passed by the start-up checks");
    }

    private ValueTask<GitResult> SpawnAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (this._path is null)
        {
            throw new GitException("git could not be started: it was not found");
        }

        ReadOnlyMemory<byte>[] argv =
        [
            "git"u8.ToArray(),
            .. new[] { "-C", repository }
                .Concat(arguments)
                .Select(static argument => new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(argument))),
        ];
        ChildOutput result = ChildProcess.Capture(
            path: this._path.Value.Span,
            arguments: argv,
            environment: this._environment,
            blockedSignals: this._blockedSignals
        );

        return result.Started
            ? ValueTask.FromResult(new GitResult(ExitCode: result.Status, Output: result.Output))
            : throw new GitException("git could not be started");
    }
}
