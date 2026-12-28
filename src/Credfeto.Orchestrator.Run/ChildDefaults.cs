using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Credfeto.Orchestrator.Run;

// What the commands run tick starts get back of the launcher's process state (slice 128 of 128 of #252). The runtime
// ignores SIGPIPE and raises the soft open-files limit to the hard one before Main runs, and a signal this process
// ignores stays ignored through each child's exec, so without this every command the tick runs would get both, where
// bash gave its commands the dispositions and limit it was started with. Apply puts the soft open-files limit back for
// this process, which every child inherits, and records the signals ignored here but not by the launcher, which
// ChildProcess sets back to their default action in each child it starts (posix_spawn's POSIX_SPAWN_SETSIGDEF). The
// launcher (oneshot) passes its own state: --ignored-signals (SigIgn as a command it ran saw it) and --open-files
// (ulimit -Sn). Without them only SIGPIPE, the one signal the runtime ignores itself, goes back to the default, and the
// soft limit becomes the usual default of 1024 (or the hard limit when that is lower).
[SupportedOSPlatform("linux")]
public static class ChildDefaults
{
    // The kernel's and systemd's default soft open-files limit
    public const ulong DefaultOpenFiles = 1024;

    private const int RLIMIT_NOFILE = 7;

    private const int SIGPIPE = 13;

    private const int SIGKILL = 9;

    private const int SIGSTOP = 19;

    // glibc keeps 32 and 33 for itself (thread cancellation and set*id)
    private const int FIRST_RESERVED = 32;

    private const int LAST_RESERVED = 33;

    private const int LAST_SIGNAL = 64;

    // glibc's struct sigaction is 152 bytes on x64 and arm64, its handler first
    private const int SIGACTION_WORDS = 32;

    // SIG_IGN, as the handler word sigaction reads back
    private const ulong IGNORED_HANDLER = 1;

    private static long _defaultSignals;

    // The signals each child gets back as their default action, bit n - 1 for signal n
    public static ulong DefaultSignals => (ulong)Interlocked.Read(ref _defaultSignals);

    // Null when the limit was set and the signals recorded, else what could not be done
    public static string? Apply(ulong? ignoredSignals, ulong? openFiles)
    {
        ulong? ignoredHere = IgnoredHere();

        if (ignoredHere is not { } ignored)
        {
            return "this process's signal dispositions cannot be read";
        }

        ulong launcherIgnored = ignoredSignals ?? (ignored & ~Bit(SIGPIPE));
        ulong[] limits = new ulong[2];

        if (NativeMethods.GetResourceLimit(resource: RLIMIT_NOFILE, limits: limits) != 0)
        {
            return "the open-files limit cannot be read";
        }

        ulong soft = openFiles ?? Math.Min(val1: DefaultOpenFiles, val2: limits[1]);

        if (soft > limits[1])
        {
            return $"the open-files limit {soft} is above the hard limit {limits[1]}";
        }

        limits[0] = soft;

        if (NativeMethods.SetResourceLimit(resource: RLIMIT_NOFILE, limits: limits) != 0)
        {
            return $"the open-files limit could not be set to {soft} (errno {Marshal.GetLastPInvokeError()})";
        }

        _ = Interlocked.Exchange(location1: ref _defaultSignals, value: (long)(ignored & ~launcherIgnored));

        return null;
    }

    // This process's soft and hard open-files limits, null when they cannot be read
    public static (ulong Soft, ulong Hard)? OpenFiles()
    {
        ulong[] limits = new ulong[2];

        return NativeMethods.GetResourceLimit(resource: RLIMIT_NOFILE, limits: limits) == 0
            ? (limits[0], limits[1])
            : null;
    }

    // The signals this process ignores now, bit n - 1 for signal n; null when one cannot be read
    public static ulong? IgnoredHere()
    {
        ulong ignored = 0;
        ulong[] action = new ulong[SIGACTION_WORDS];

        for (int signal = 1; signal <= LAST_SIGNAL; ++signal)
        {
            if (signal is SIGKILL or SIGSTOP or >= FIRST_RESERVED and <= LAST_RESERVED)
            {
                continue;
            }

            if (NativeMethods.SignalAction(signal: signal, action: IntPtr.Zero, previous: action) != 0)
            {
                return null;
            }

            if (action[0] == IGNORED_HANDLER)
            {
                ignored |= Bit(signal);
            }
        }

        return ignored;
    }

    private static ulong Bit(int signal)
    {
        return 1UL << (signal - 1);
    }
}
