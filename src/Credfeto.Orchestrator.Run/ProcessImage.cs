using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Credfeto.Orchestrator.Run;

// The real process, through libc. Only run exec calls Restore and Exec, right before it is replaced, or Restore, Spawn,
// WaitForwarding and EndAs (--child, slice 117 of ~123), right before it starts oneshot and from then until it ends,
// with OpenLoopChannel (--loop, slice 118 of ~123) before it starts it.
[SupportedOSPlatform("linux")]
public sealed class ProcessImage : IProcessImage
{
    private const int READ_AND_RUN = 4 | 1;

    private const int RLIMIT_NOFILE = 7;

    private const int SIG_UNBLOCK = 1;

    private const int SIG_SETMASK = 2;

    // posix_spawnattr_t is 336 bytes on x64 and arm64; POSIX_SPAWN_SETSIGMASK
    private const int SPAWN_ATTRIBUTES_BYTES = 512;

    private const short SET_SIGNAL_MASK = 0x08;

    // waitid's P_PID, WEXITED and WNOWAIT (the child is left to be reaped), siginfo_t's size; EINTR
    private const int BY_PID = 1;

    private const int EXITED = 4;

    private const int NO_WAIT = 0x01000000;

    private const int SIGNAL_INFO_BYTES = 128;

    private const int INTERRUPTED = 4;

    private const int SIGNAL_BITS = 0x7f;

    // pipe2's O_CLOEXEC, poll's POLLIN, SYS_pidfd_open, the size of each read of the loop's requests
    private const int CLOSE_ON_EXEC = 0x80000;

    private const int POLL_IN = 0x0001;

    private const int PIDFD_OPEN = 434;

    private const int REQUEST_BYTES = 256;

    private const int SIGNALLED = 128;

    private const int SIGKILL = 9;

    private const int SIGSTOP = 19;

    // glibc keeps 32 and 33 for itself (thread cancellation and set*id) and refuses to change them
    private const int FIRST_RESERVED = 32;

    private const int LAST_RESERVED = 33;

    private const int LAST_SIGNAL = 64;

    // glibc's struct sigaction is 152 bytes on x64 and arm64, its handler first; sigset_t is 128 bytes
    private const int SIGACTION_WORDS = 32;

    private const int SIGSET_WORDS = 16;

    // SIG_IGN, as the handler word sigaction reads back
    private const ulong IGNORED_HANDLER = 1;

    private static readonly IntPtr SignalDefault = IntPtr.Zero;

    private static readonly IntPtr SignalIgnore = new(1);

    private static readonly IntPtr SignalError = new(-1);

    public string? CannotRun(ReadOnlySpan<byte> path)
    {
        byte[] name = NulTerminated(path);
        IntPtr directory = NativeMethods.OpenDirectory(name);

        if (directory != IntPtr.Zero)
        {
            _ = NativeMethods.CloseDirectory(directory);

            return "is a directory";
        }

        return NativeMethods.Access(path: name, mode: READ_AND_RUN) == 0
            ? null
            : $"cannot be read and run (errno {Marshal.GetLastPInvokeError()})";
    }

    public ulong? OpenFilesHardLimit()
    {
        ulong[] limits = new ulong[2];

        return NativeMethods.GetResourceLimit(resource: RLIMIT_NOFILE, limits: limits) == 0 ? limits[1] : null;
    }

    public string? Restore(ulong ignoredSignals, ulong blockedSignals, ulong openFiles)
    {
        for (int signal = 1; signal <= LAST_SIGNAL; ++signal)
        {
            if (signal is SIGKILL or SIGSTOP or >= FIRST_RESERVED and <= LAST_RESERVED)
            {
                continue;
            }

            bool ignore = ((ignoredSignals >> (signal - 1)) & 1) != 0;

            if (!SetDisposition(signal: signal, ignore: ignore))
            {
                return $"signal {signal} could not be set to {(ignore ? "ignored" : "default")}";
            }
        }

        ulong[] limits = new ulong[2];

        if (NativeMethods.GetResourceLimit(resource: RLIMIT_NOFILE, limits: limits) != 0)
        {
            return "the open-files limit cannot be read";
        }

        limits[0] = openFiles;

        if (NativeMethods.SetResourceLimit(resource: RLIMIT_NOFILE, limits: limits) != 0)
        {
            return $"the open-files limit could not be set to {openFiles} (errno {Marshal.GetLastPInvokeError()})";
        }

        ulong[] set = new ulong[SIGSET_WORDS];
        set[0] = blockedSignals;

        int failed = NativeMethods.ThreadSignalMask(how: SIG_SETMASK, set: set, previous: IntPtr.Zero);

        return failed == 0 ? null : $"the blocked signals could not be set (errno {failed})";
    }

    public string? SetVariable(string name, ReadOnlySpan<byte> value)
    {
        byte[] key = NulTerminated(System.Text.Encoding.ASCII.GetBytes(name));

        if (NativeMethods.UnsetVariable(key) != 0)
        {
            return $"{name} could not be removed from the environment (errno {Marshal.GetLastPInvokeError()})";
        }

        return NativeMethods.SetVariable(name: key, value: NulTerminated(value), overwrite: 1) == 0
            ? null
            : $"{name} could not be set in the environment (errno {Marshal.GetLastPInvokeError()})";
    }

    public string? UnsetVariable(string name)
    {
        return NativeMethods.UnsetVariable(NulTerminated(System.Text.Encoding.ASCII.GetBytes(name))) == 0
            ? null
            : $"{name} could not be removed from the environment (errno {Marshal.GetLastPInvokeError()})";
    }

    public int Exec(ReadOnlySpan<byte> path, IReadOnlyList<ReadOnlyMemory<byte>> arguments)
    {
        byte[] name = NulTerminated(path);
        IntPtr[] pointers = new IntPtr[arguments.Count + 1];

        try
        {
            for (int i = 0; i < arguments.Count; ++i)
            {
                byte[] argument = NulTerminated(arguments[i].Span);
                pointers[i] = Marshal.AllocHGlobal(argument.Length);
                Marshal.Copy(source: argument, startIndex: 0, destination: pointers[i], length: argument.Length);
            }

            _ = NativeMethods.Execute(path: name, arguments: pointers);

            return Marshal.GetLastPInvokeError();
        }
        finally
        {
            foreach (IntPtr pointer in pointers)
            {
                if (pointer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(pointer);
                }
            }
        }
    }

    public int Spawn(ReadOnlySpan<byte> path, IReadOnlyList<ReadOnlyMemory<byte>> arguments, ulong blockedSignals)
    {
        byte[] name = NulTerminated(path);
        IntPtr[] pointers = new IntPtr[arguments.Count + 1];
        IntPtr attributes = Marshal.AllocHGlobal(SPAWN_ATTRIBUTES_BYTES);

        try
        {
            for (int i = 0; i < arguments.Count; ++i)
            {
                byte[] argument = NulTerminated(arguments[i].Span);
                pointers[i] = Marshal.AllocHGlobal(argument.Length);
                Marshal.Copy(source: argument, startIndex: 0, destination: pointers[i], length: argument.Length);
            }

            return SpawnWith(name: name, arguments: pointers, attributes: attributes, blockedSignals: blockedSignals);
        }
        finally
        {
            foreach (IntPtr pointer in pointers)
            {
                if (pointer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(pointer);
                }
            }

            Marshal.FreeHGlobal(attributes);
        }
    }

    public void Close(int descriptor)
    {
        _ = NativeMethods.Close(descriptor);
    }

    public LoopChannel? OpenLoopChannel()
    {
        int[] toChild = new int[2];

        if (NativeMethods.Pipe(descriptors: toChild, flags: CLOSE_ON_EXEC) != 0)
        {
            return null;
        }

        int[] fromChild = new int[2];

        if (NativeMethods.Pipe(descriptors: fromChild, flags: CLOSE_ON_EXEC) != 0)
        {
            _ = NativeMethods.Close(toChild[0]);
            _ = NativeMethods.Close(toChild[1]);

            return null;
        }

        return new(ChildReads: toChild[0], ToChild: toChild[1], FromChild: fromChild[0], ChildWrites: fromChild[1]);
    }

    public int WaitForwarding(int pid, ulong forward, LoopService? loop)
    {
        Lock gate = new();
        bool ended = false;
        List<PosixSignalRegistration> registrations = [];

        try
        {
            for (int signal = 1; signal <= LAST_SIGNAL; ++signal)
            {
                if (((forward >> (signal - 1)) & 1) == 0)
                {
                    continue;
                }

                int number = signal;
                registrations.Add(PosixSignalRegistration.Create(signal: (PosixSignal)number, handler: context =>
                    {
                        context.Cancel = true;

                        lock (gate)
                        {
                            if (!ended)
                            {
                                _ = NativeMethods.Kill(pid: pid, signal: number);
                            }
                        }
                    }));
            }

            if (loop is not null)
            {
                Serve(pid: pid, loop: loop);
            }

            // Waits without reaping, so the pid stays the child's until no signal can be sent on to it any more
            int failed = WaitUntilEnded(pid);

            lock (gate)
            {
                ended = true;
            }

            return failed == 0 ? Reap(pid) : -failed;
        }
        finally
        {
            foreach (PosixSignalRegistration registration in registrations)
            {
                registration.Dispose();
            }
        }
    }

    public int EndAs(int waitStatus)
    {
        int signal = waitStatus & SIGNAL_BITS;

        if (signal == 0)
        {
            return (waitStatus >> 8) & 0xff;
        }

        _ = NativeMethods.Signal(signal: signal, handler: SignalDefault);
        ulong[] set = new ulong[SIGSET_WORDS];
        set[0] = 1UL << (signal - 1);
        _ = NativeMethods.ThreadSignalMask(how: SIG_UNBLOCK, set: set, previous: IntPtr.Zero);
        _ = NativeMethods.Raise(signal);

        return SIGNALLED + signal;
    }

    private static int SpawnWith(byte[] name, IntPtr[] arguments, IntPtr attributes, ulong blockedSignals)
    {
        if (NativeMethods.SpawnAttributesInit(attributes) != 0)
        {
            return -1;
        }

        try
        {
            ulong[] set = new ulong[SIGSET_WORDS];
            set[0] = blockedSignals;

            if (
                NativeMethods.SpawnAttributesSignalMask(attributes: attributes, set: set) != 0
                || NativeMethods.SpawnAttributesFlags(attributes: attributes, flags: SET_SIGNAL_MASK) != 0
            )
            {
                return -1;
            }

            int error = NativeMethods.SpawnInEnvironment(
                pid: out int pid,
                path: name,
                actions: IntPtr.Zero,
                attributes: attributes,
                arguments: arguments,
                environment: Environment()
            );

            return error == 0 ? pid : -error;
        }
        finally
        {
            _ = NativeMethods.SpawnAttributesDestroy(attributes);
        }
    }

    // libc's environ as it is now, with the entries setenv put there: what execv would have passed on
    private static IntPtr Environment()
    {
        IntPtr address = NativeLibrary.GetExport(handle: NativeLibrary.GetMainProgramHandle(), name: "environ");

        return Marshal.ReadIntPtr(address);
    }

    // Answers the loop's requests until the child has ended (its pidfd readable), or until the run stops answering; the
    // child is not reaped here. The channel's other ends stay open until this process ends, so their numbers in its
    // descriptor table never name another file the child could open.
    private static void Serve(int pid, LoopService loop)
    {
        loop.Skeleton.Child = pid;
        int child = (int)NativeMethods.SystemCall(number: PIDFD_OPEN, pid: pid, flags: 0);

        if (child < 0)
        {
            _ = NativeMethods.Close(loop.Channel.ToChild);
            loop.Stopped = true;

            return;
        }

        try
        {
            ServeUntilEnded(child: child, loop: loop);
        }
        finally
        {
            _ = NativeMethods.Close(child);
        }
    }

    private static void ServeUntilEnded(int child, LoopService loop)
    {
        int[] polled = [loop.Channel.FromChild, POLL_IN, child, POLL_IN];
        byte[] buffer = new byte[REQUEST_BYTES];

        while (true)
        {
            polled[1] = POLL_IN;
            polled[3] = POLL_IN;

            if (NativeMethods.Poll(descriptors: polled, count: 2, timeout: -1) < 0)
            {
                if (Marshal.GetLastPInvokeError() == INTERRUPTED)
                {
                    continue;
                }

                // poll failed for good: WaitUntilEnded waits for the child as without a loop
                StopAnswering(loop: loop, polled: polled);

                return;
            }

            if (polled[3] >> 16 != 0)
            {
                return;
            }

            if (polled[1] >> 16 != 0 && !Answer(loop: loop, buffer: buffer))
            {
                StopAnswering(loop: loop, polled: polled);
            }
        }
    }

    // Reads what the child wrote and writes the skeleton's answers; false when the run is to stop answering
    private static bool Answer(LoopService loop, byte[] buffer)
    {
        nint read = NativeMethods.Read(descriptor: loop.Channel.FromChild, buffer: buffer, count: buffer.Length);

        if (read < 0)
        {
            return Marshal.GetLastPInvokeError() == INTERRUPTED;
        }

        if (read == 0)
        {
            return false;
        }

        byte[]? answers = loop.Skeleton.Take(buffer.AsSpan(start: 0, length: (int)read));

        return answers is not null && WriteAll(descriptor: loop.Channel.ToChild, bytes: answers);
    }

    private static bool WriteAll(int descriptor, byte[] bytes)
    {
        int done = 0;

        while (done < bytes.Length)
        {
            byte[] rest = bytes[done..];
            nint written = NativeMethods.Write(descriptor: descriptor, buffer: rest, count: rest.Length);

            if (written < 0)
            {
                if (Marshal.GetLastPInvokeError() == INTERRUPTED)
                {
                    continue;
                }

                return false;
            }

            done += (int)written;
        }

        return true;
    }

    // The child then reads the end of the file (no other process writes that pipe); its requests are no longer read
    private static void StopAnswering(LoopService loop, int[] polled)
    {
        if (polled[0] >= 0)
        {
            _ = NativeMethods.Close(loop.Channel.ToChild);
            loop.Stopped = true;
            polled[0] = -1;
        }
    }

    // 0 once the child has ended (still to be reaped), else the error number
    private static int WaitUntilEnded(int pid)
    {
        byte[] info = new byte[SIGNAL_INFO_BYTES];

        while (true)
        {
            if (NativeMethods.WaitForState(type: BY_PID, pid: pid, info: info, options: EXITED | NO_WAIT) == 0)
            {
                return 0;
            }

            int error = Marshal.GetLastPInvokeError();

            if (error != INTERRUPTED)
            {
                return error;
            }
        }
    }

    private static int Reap(int pid)
    {
        while (true)
        {
            if (NativeMethods.WaitForChild(pid: pid, status: out int status, options: 0) == pid)
            {
                return status;
            }

            int error = Marshal.GetLastPInvokeError();

            if (error != INTERRUPTED)
            {
                return -error;
            }
        }
    }

    // Leaves a signal caught by the runtime alone (execv sets it to the default), ignores one bash ignored and puts one
    // bash did not ignore back to the default
    private static bool SetDisposition(int signal, bool ignore)
    {
        ulong[] previous = new ulong[SIGACTION_WORDS];

        if (NativeMethods.SignalAction(signal: signal, action: IntPtr.Zero, previous: previous) != 0)
        {
            return !ignore;
        }

        bool ignored = previous[0] == IGNORED_HANDLER;

        if (ignore == ignored)
        {
            return true;
        }

        return NativeMethods.Signal(signal: signal, handler: ignore ? SignalIgnore : SignalDefault) != SignalError;
    }

    private static byte[] NulTerminated(ReadOnlySpan<byte> text)
    {
        byte[] terminated = new byte[text.Length + 1];
        text.CopyTo(terminated);

        return terminated;
    }
}
