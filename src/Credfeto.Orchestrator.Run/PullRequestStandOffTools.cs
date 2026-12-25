using System;
using System.Collections.Generic;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.Run;

// PullRequestStandOff's commands and checks, run as the child oneshot's bash ran them (slice 123 of ~132 of #252):
// posix_spawn with bash's redirections (ChildProcess) and the signal mask bash's children got (run's
// --blocked-signals), the commands found and the child's standard files, umask and cgroup checked as
// PullRequestBlockedTools does; the warn lines written straight to this process's stderr, as lib/core's
[SupportedOSPlatform("linux")]
public sealed class PullRequestStandOffTools : IPullRequestStandOffTools
{
    private readonly ulong _blockedSignals;
    private readonly PullRequestBlockedTools _checks;

    public PullRequestStandOffTools(ulong blockedSignals)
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

    public ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        return this._checks.ReadFromNull(path: path, arguments: arguments, environment: environment);
    }

    public ChildOutput ReadFromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    )
    {
        return ChildProcess.ReadFromInput(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals,
            input: input
        );
    }

    public ChildOutput ReadFromInputQuietly(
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

    public void Warn(ReadOnlySpan<byte> message)
    {
        this._checks.Warn(message);
    }
}
