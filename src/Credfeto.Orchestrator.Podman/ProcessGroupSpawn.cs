using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.Podman;

// posix_spawn for TimedProcessGroup (slice 137 of 140 of #252): the child leads a new process group, reads
// /dev/null, writes to the pipes' write ends when its output is captured (else to this process's stdout and stderr),
// has an empty signal mask and timeout's child's signals at their default action
[SupportedOSPlatform("linux")]
internal static class ProcessGroupSpawn
{
    // POSIX_SPAWN_SETPGROUP, POSIX_SPAWN_SETSIGDEF and POSIX_SPAWN_SETSIGMASK
    private const short FLAGS = 0x02 | 0x04 | 0x08;

    // HUP, INT, QUIT, PIPE, ALRM, TERM, CHLD, TTIN and TTOU, bit n - 1 for signal n
    private const ulong DEFAULT_SIGNALS =
        (1UL << 0)
        | (1UL << 1)
        | (1UL << 2)
        | (1UL << 12)
        | (1UL << 13)
        | (1UL << 14)
        | (1UL << 16)
        | (1UL << 20)
        | (1UL << 21);

    private const int SIGSET_WORDS = 16;

    // glibc's posix_spawn_file_actions_t is 80 bytes and posix_spawnattr_t 336 on x64 and arm64
    private const int SPAWN_DATA_BYTES = 512;

    private const int CLOSE_ON_EXEC = 0x80000;

    private const int INPUT = 0;

    private const int OUTPUT = 1;

    private const int ERROR = 2;

    private const int READ_ONLY = 0;

    // ENOENT, EACCES, ENOTDIR, ENODEV, ESTALE and ETIMEDOUT: the candidates execvp moves past
    private const int NO_SUCH_FILE = 2;

    private const int ACCESS_DENIED = 13;

    private const int NO_DEVICE = 19;

    private const int NOT_DIRECTORY = 20;

    private const int TIMED_OUT = 110;

    private const int STALE = 116;

    private static readonly byte[] Null = "/dev/null\0"u8.ToArray();

    // Both ends close on exec: the child's stdout and stderr are duplicates, which do not
    public static int[] Pipe()
    {
        int[] descriptors = new int[2];

        if (NativeMethods.Pipe(descriptors: descriptors, flags: CLOSE_ON_EXEC) != 0)
        {
            throw new PodmanException("a pipe for the container run's output could not be made");
        }

        return descriptors;
    }

    // The child's pid from the first candidate that starts, or 0 and the error number, as execvp tries a PATH
    public static int First(
        IReadOnlyList<string> candidates,
        IReadOnlyList<byte[]> arguments,
        IReadOnlyList<byte[]> environment,
        int[] output,
        int[] errors,
        out int error
    )
    {
        error = NO_SUCH_FILE;
        bool denied = false;

        foreach (string candidate in candidates)
        {
            int result = Spawn(
                path: Terminated(candidate),
                arguments: arguments,
                environment: environment,
                output: output,
                errors: errors
            );

            if (result > 0)
            {
                return result;
            }

            error = -result;
            denied |= error == ACCESS_DENIED;

            if (!Skipped(error))
            {
                return 0;
            }
        }

        if (denied)
        {
            error = ACCESS_DENIED;
        }

        return 0;
    }

    private static bool Skipped(int error)
    {
        return error is NO_SUCH_FILE or ACCESS_DENIED or NO_DEVICE or NOT_DIRECTORY or TIMED_OUT or STALE;
    }

    // The child's pid, or the error number, negated
    private static int Spawn(
        byte[] path,
        IReadOnlyList<byte[]> arguments,
        IReadOnlyList<byte[]> environment,
        int[] output,
        int[] errors
    )
    {
        IntPtr actions = Marshal.AllocHGlobal(SPAWN_DATA_BYTES);
        IntPtr attributes = Marshal.AllocHGlobal(SPAWN_DATA_BYTES);
        IntPtr[] argv = Pointers(arguments);
        IntPtr[] envp = Pointers(environment);

        try
        {
            if (NativeMethods.SpawnActionsInit(actions) != 0)
            {
                throw new PodmanException("the container run could not be set up");
            }

            try
            {
                Redirect(actions: actions, output: output, errors: errors);

                return WithAttributes(path: path, actions: actions, attributes: attributes, argv: argv, envp: envp);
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

    private static void Redirect(IntPtr actions, int[] output, int[] errors)
    {
        bool redirected =
            NativeMethods.SpawnActionsOpen(actions: actions, descriptor: INPUT, path: Null, flags: READ_ONLY, mode: 0)
                == 0
            && (
                output.Length == 0
                || NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: output[1], target: OUTPUT) == 0
                    && NativeMethods.SpawnActionsDuplicate(actions: actions, descriptor: errors[1], target: ERROR) == 0
            );

        if (!redirected)
        {
            throw new PodmanException("the container run's stdin and output could not be set up");
        }
    }

    private static int WithAttributes(byte[] path, IntPtr actions, IntPtr attributes, IntPtr[] argv, IntPtr[] envp)
    {
        if (NativeMethods.SpawnAttributesInit(attributes) != 0)
        {
            throw new PodmanException("the container run could not be set up");
        }

        try
        {
            ulong[] mask = new ulong[SIGSET_WORDS];
            ulong[] defaults = new ulong[SIGSET_WORDS];
            defaults[0] = DEFAULT_SIGNALS;

            if (
                NativeMethods.SpawnAttributesSignalMask(attributes: attributes, set: mask) != 0
                || NativeMethods.SpawnAttributesSignalDefaults(attributes: attributes, set: defaults) != 0
                || NativeMethods.SpawnAttributesGroup(attributes: attributes, group: 0) != 0
                || NativeMethods.SpawnAttributesFlags(attributes: attributes, flags: FLAGS) != 0
            )
            {
                throw new PodmanException("the container run could not be set up");
            }

            int error = NativeMethods.Spawn(
                pid: out int pid,
                path: path,
                actions: actions,
                attributes: attributes,
                arguments: argv,
                environment: envp
            );

            return error == 0 ? pid : -error;
        }
        finally
        {
            _ = NativeMethods.SpawnAttributesDestroy(attributes);
        }
    }

    private static IntPtr[] Pointers(IReadOnlyList<byte[]> texts)
    {
        IntPtr[] pointers = new IntPtr[texts.Count + 1];

        for (int i = 0; i < texts.Count; ++i)
        {
            byte[] text = Terminated(texts[i]);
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

    private static byte[] Terminated(string text)
    {
        return Terminated(System.Text.Encoding.UTF8.GetBytes(text));
    }

    private static byte[] Terminated(ReadOnlySpan<byte> text)
    {
        byte[] terminated = new byte[text.Length + 1];
        text.CopyTo(terminated);

        return terminated;
    }
}
