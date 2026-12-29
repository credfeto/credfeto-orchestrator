using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// PullRequestBlocked's commands and checks, run as the child oneshot's bash ran them (slice 120 of ~127 of #252):
// posix_spawn with bash's redirections (ChildProcess) and the signal mask bash's children got (run's
// --blocked-signals), the commands found as PullRequestReadTools finds them; the standard files compared with kcmp,
// the umask and cgroup from /proc; the warnings written straight to this process's stderr, as lib/core's warn
[SupportedOSPlatform("linux")]
public sealed class PullRequestBlockedTools : IPullRequestBlockedTools
{
    // kcmp's KCMP_FILE, and its system call number on x64 and arm64
    private const int SAME_FILE = 0;

    private const int COMPARE_X64 = 312;

    private const int COMPARE_ARM64 = 272;

    private const int STANDARD_FILES = 3;

    private static readonly byte[] UmaskField = "Umask:"u8.ToArray();

    private readonly ulong _blockedSignals;
    private readonly PullRequestReadTools _lookup;

    public PullRequestBlockedTools(ulong blockedSignals)
    {
        this._blockedSignals = blockedSignals;
        // Only its path and file lookups are used, none of which waits on the clock
        this._lookup = new(blockedSignals: blockedSignals, time: TimeProvider.System);
    }

    public bool SameWorkingDirectory(int child)
    {
        return this._lookup.SameWorkingDirectory(child);
    }

    public byte[]? Find(IReadOnlyList<string> directories, string name)
    {
        return this._lookup.Find(directories: directories, name: name);
    }

    public bool CanRun(ReadOnlySpan<byte> path)
    {
        return this._lookup.CanRun(path);
    }

    public bool SameStandardFiles(int child)
    {
        nint number = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => COMPARE_X64,
            Architecture.Arm64 => COMPARE_ARM64,
            _ => -1,
        };

        if (number < 0)
        {
            return false;
        }

        int self = Environment.ProcessId;

        for (int descriptor = 0; descriptor < STANDARD_FILES; ++descriptor)
        {
            nint compared = NativeMethods.CompareProcesses(
                number: number,
                first: self,
                second: child,
                type: SAME_FILE,
                one: descriptor,
                other: descriptor
            );

            if (compared != 0)
            {
                return false;
            }
        }

        return true;
    }

    public bool SameSettings(int child)
    {
        string proc = "/proc/" + child.ToString(CultureInfo.InvariantCulture);
        byte[]? ownStatus = this._lookup.ReadAll("/proc/self/status"u8);
        byte[]? theirStatus = this._lookup.ReadAll(Encoding.ASCII.GetBytes(proc + "/status"));
        byte[]? ownCgroup = this._lookup.ReadAll("/proc/self/cgroup"u8);
        byte[]? theirCgroup = this._lookup.ReadAll(Encoding.ASCII.GetBytes(proc + "/cgroup"));

        if (ownStatus is null || theirStatus is null || ownCgroup is null || theirCgroup is null)
        {
            return false;
        }

        byte[]? ownMask = Umask(ownStatus);

        return ownMask is not null
            && Umask(theirStatus) is { } theirMask
            && ownMask.AsSpan().SequenceEqual(theirMask)
            && ownCgroup.AsSpan().SequenceEqual(theirCgroup);
    }

    public ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        return ChildProcess.Read(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals
        );
    }

    public int RunFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        return ChildProcess.RunFromNull(
            path: path,
            arguments: arguments,
            environment: environment,
            blockedSignals: this._blockedSignals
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

    public void Warn(ReadOnlySpan<byte> message)
    {
        bool terminal = Terminal.Is(Terminal.ERROR);
        byte[] line = BashLog.WarnLine(message: message, terminal: terminal);
        _ = PullRequestReadTools.WriteAll(descriptor: Terminal.ERROR, bytes: line);
    }

    // The status file's Umask line, or null when it has none
    private static byte[]? Umask(byte[] status)
    {
        ReadOnlySpan<byte> rest = status;

        while (!rest.IsEmpty)
        {
            int end = rest.IndexOf((byte)'\n');
            ReadOnlySpan<byte> line = end < 0 ? rest : rest[..end];

            if (line.StartsWith(UmaskField))
            {
                return line.ToArray();
            }

            rest = end < 0 ? [] : rest[(end + 1)..];
        }

        return null;
    }
}
