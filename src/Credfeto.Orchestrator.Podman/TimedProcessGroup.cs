using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Credfeto.Orchestrator.Podman;

// A command started and watched as coreutils timeout starts and watches it (slice 137 of 140 of #252). It leads a
// process group of its own, its stdin is /dev/null, and HUP, INT, QUIT, PIPE, ALRM, TERM, CHLD, TTIN and TTOU are at
// their default action, as timeout's child had them once exec reset the handlers timeout set. When the duration runs
// out, or the run is stopped, the command and its group get the signal (SIGTERM) and then SIGCONT, and the grace
// starts: when that runs out the group gets SIGKILL, which also ended timeout itself (137). A later stop only sends
// SIGTERM again. Nothing is signalled once the command has ended, and it is only reaped after that is recorded, so a
// signal never reaches a process group that is no longer the command's.
[SupportedOSPlatform("linux")]
internal sealed class TimedProcessGroup : IDisposable
{
    public const int TimedOut = 124;

    public const int Killed = 137;

    private const int SIGKILL = 9;

    private const int SIGTERM = 15;

    private const int SIGCONT = 18;

    private const int SIGNALLED = 128;

    private const int SIGNAL_BITS = 0x7f;

    private const int CORE_DUMPED = 0x80;

    // P_PID, WEXITED and WNOWAIT: the command's end seen, and it left to be reaped
    private const int BY_PID = 1;

    private const int EXITED = 4;

    private const int NO_WAIT = 0x01000000;

    private const int INTERRUPTED = 4;

    private readonly int[] _descriptors;

    private readonly Lock _lock = new();

    private readonly int _pid;

    private Timer? _alarm;

    private bool _exited;

    private bool _killed;

    private TimeSpan _killAfter;

    private int _termSignal;

    private bool _timedOut;

    private TimedProcessGroup(int pid, int[] descriptors)
    {
        this._pid = pid;
        this._descriptors = descriptors;
        this._termSignal = SIGTERM;
    }

    // Whether the command's end was a core dump, which timeout reports
    public bool DumpedCore { get; private set; }

    public void Dispose()
    {
        lock (this._lock)
        {
            this._alarm?.Dispose();
            this._alarm = null;
        }

        for (int i = 0; i < this._descriptors.Length; ++i)
        {
            CloseOnce(this._descriptors, i);
        }
    }

    // The command started from the first of the candidate paths it could be, or null and the error number of the
    // last candidate that could not be started (EACCES when any could not be run, as execvp reports it)
    public static TimedProcessGroup? Start(
        IReadOnlyList<string> candidates,
        IReadOnlyList<byte[]> arguments,
        IReadOnlyList<byte[]> environment,
        bool captured,
        out int error
    )
    {
        int[] output = captured ? ProcessGroupSpawn.Pipe() : [];
        int[] errors = captured ? ProcessGroupSpawn.Pipe() : [];

        int pid = 0;

        try
        {
            pid = ProcessGroupSpawn.First(
                candidates: candidates,
                arguments: arguments,
                environment: environment,
                output: output,
                errors: errors,
                error: out error
            );

            return pid > 0 ? new(pid: pid, descriptors: Readers(output: output, errors: errors)) : null;
        }
        finally
        {
            CloseOnce(output, 1);
            CloseOnce(errors, 1);

            if (pid <= 0)
            {
                CloseOnce(output, 0);
                CloseOnce(errors, 0);
            }
        }
    }

    // The duration starts; none when it is not more than zero
    public void Arm(TimeSpan duration, TimeSpan killAfter)
    {
        lock (this._lock)
        {
            this._killAfter = killAfter;

            if (!this._exited)
            {
                this.SetAlarm(duration);
            }
        }
    }

    // The run was stopped: timeout passing on the SIGTERM it was sent
    public void Stop()
    {
        this.Cleanup(alarm: false);
    }

    // Copies the command's output (when captured) to output and errors, waits for the command to end, and returns
    // the status timeout exited with
    public async Task<int> WaitAsync(Stream? output, Stream? errors)
    {
        Task<int> ended = Task.Factory.StartNew(
            function: this.WaitForEnd,
            cancellationToken: CancellationToken.None,
            creationOptions: TaskCreationOptions.LongRunning,
            scheduler: TaskScheduler.Default
        );

        Task copiedOutput = this.CopyAsync(index: 0, destination: output);
        Task copiedErrors = this.CopyAsync(index: 1, destination: errors);
        await copiedOutput;
        await copiedErrors;
        int status = await ended;

        return this.StatusOf(status);
    }

    // Everything the pipe gives until its end, whatever happens, so nothing the command printed is lost
    private async Task CopyAsync(int index, Stream? destination)
    {
        if (destination is null || this._descriptors.Length <= index)
        {
            return;
        }

        using SafePipeHandle handle = new(preexistingHandle: this._descriptors[index], ownsHandle: true);
        this._descriptors[index] = -1;
        await using AnonymousPipeClientStream reader = new(direction: PipeDirection.In, safePipeHandle: handle);
        await reader.CopyToAsync(destination: destination, cancellationToken: CancellationToken.None);
        await destination.FlushAsync(CancellationToken.None);
    }

    private void Alarm()
    {
        this.Cleanup(alarm: true);
    }

    private void Cleanup(bool alarm)
    {
        lock (this._lock)
        {
            if (this._exited)
            {
                return;
            }

            int signal = SIGTERM;

            if (alarm)
            {
                this._timedOut = true;
                signal = this._termSignal;
            }

            if (this._killAfter > TimeSpan.Zero)
            {
                this._termSignal = SIGKILL;
                this.SetAlarm(this._killAfter);
                this._killAfter = TimeSpan.Zero;
            }

            this.Send(signal);

            if (signal == SIGKILL)
            {
                this._killed = true;
            }
            else
            {
                this.Send(SIGCONT);
            }
        }
    }

    // The command itself, in case it has left the group, then the group; one already gone is passed over
    private void Send(int signal)
    {
        _ = NativeMethods.Kill(pid: this._pid, signal: signal);
        _ = NativeMethods.Kill(pid: -this._pid, signal: signal);
    }

    // One timer, as timeout has one alarm: setting it again replaces what it was set to
    private void SetAlarm(TimeSpan due)
    {
        TimeSpan when = due > TimeSpan.Zero ? due : Timeout.InfiniteTimeSpan;

        if (this._alarm is null)
        {
            this._alarm = new(
                callback: static state => ((TimedProcessGroup)state!).Alarm(),
                state: this,
                dueTime: when,
                period: Timeout.InfiniteTimeSpan
            );

            return;
        }

        _ = this._alarm.Change(dueTime: when, period: Timeout.InfiniteTimeSpan);
    }

    // The command's wait status: its end seen first without reaping it, so no signal is sent after it
    private int WaitForEnd()
    {
        this.WaitUntilEnded();

        lock (this._lock)
        {
            this._exited = true;
            _ = this._alarm?.Change(dueTime: Timeout.InfiniteTimeSpan, period: Timeout.InfiniteTimeSpan);
        }

        while (true)
        {
            if (NativeMethods.WaitForChild(pid: this._pid, status: out int status, options: 0) == this._pid)
            {
                return status;
            }

            if (Marshal.GetLastPInvokeError() != INTERRUPTED)
            {
                throw new PodmanException("the container run could not be waited for");
            }
        }
    }

    // Returns once the command has ended (or cannot be watched), leaving it to be reaped
    private void WaitUntilEnded()
    {
        byte[] info = new byte[128];

        while (true)
        {
            if (
                NativeMethods.WaitForState(type: BY_PID, pid: this._pid, info: info, options: EXITED | NO_WAIT) == 0
                || Marshal.GetLastPInvokeError() != INTERRUPTED
            )
            {
                return;
            }
        }
    }

    // As timeout sets its status: 137 once it sent SIGKILL (which ended it too); the command's exit status, or 124
    // when it timed out; on a signal, 128 + the signal when it had not timed out (timeout raising it again), else 137
    // for SIGKILL and 124 for any other
    private int StatusOf(int status)
    {
        lock (this._lock)
        {
            if (this._killed)
            {
                return Killed;
            }

            int signal = status & SIGNAL_BITS;

            if (signal == 0)
            {
                return this._timedOut ? TimedOut : (status >> 8) & 0xff;
            }

            this.DumpedCore = (status & CORE_DUMPED) != 0;

            return this._timedOut ? TimedOutOn(signal) : SIGNALLED + signal;
        }
    }

    private static int TimedOutOn(int signal)
    {
        return signal == SIGKILL ? Killed : TimedOut;
    }

    // The read ends, taken from the pipes so they are closed once, by the group
    private static int[] Readers(int[] output, int[] errors)
    {
        if (output.Length == 0)
        {
            return [];
        }

        int[] readers = [output[0], errors[0]];
        output[0] = -1;
        errors[0] = -1;

        return readers;
    }

    private static void CloseOnce(int[] descriptors, int index)
    {
        if (descriptors.Length > index && descriptors[index] >= 0)
        {
            _ = NativeMethods.Close(descriptors[index]);
            descriptors[index] = -1;
        }
    }
}
