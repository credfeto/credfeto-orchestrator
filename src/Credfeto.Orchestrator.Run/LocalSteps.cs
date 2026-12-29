using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The small file and time steps the tick once ran as coreutils commands (sleep, mktemp, rm -f, mkdir -p, touch, cat,
// date +%s), done in this process (slice 129 of 141 of #252): no command is looked up or started for them
[SupportedOSPlatform("linux")]
public static class LocalSteps
{
    // O_RDWR | O_CREAT | O_EXCL | O_CLOEXEC
    private const int CREATE_NEW = 0x2 | 0x40 | 0x80 | 0x80000;

    // EEXIST
    private const int EXISTS = 17;

    // EINTR
    private const int INTERRUPTED = 4;

    private const uint PRIVATE_FILE = 0x180;

    private const uint PRIVATE_DIRECTORY = 0x1C0;

    private const int NAME_LENGTH = 10;

    // As many names as mktemp tries before it gives up
    private const int ATTEMPTS = 100;

    private const string NAME_CHARACTERS = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    // date +%s
    public static long Now()
    {
        return TimeProvider.System.GetUtcNow().ToUnixTimeSeconds();
    }

    // sleep <seconds>, as sleep(1) sleeps: nanosleep on this thread, again for what is left after a signal (no timer
    // thread is started); nothing for none
    public static void Pause(int seconds)
    {
        if (seconds <= 0)
        {
            return;
        }

        long[] requested = [seconds, 0];
        long[] remaining = new long[2];

        while (NativeMethods.Sleep(requested: requested, remaining: remaining) != 0)
        {
            if (Marshal.GetLastPInvokeError() != INTERRUPTED)
            {
                return;
            }

            (requested, remaining) = (remaining, requested);
        }
    }

    // sleep <seconds> for a plain decimal number of seconds; anything else sleeps not at all
    public static void Pause(ReadOnlySpan<byte> seconds)
    {
        if (PullRequestRead.Plain(text: seconds, value: out int value))
        {
            Pause(value);
        }
    }

    // mktemp [--suffix=<suffix>] with TMPDIR as the environment gives it: a new empty file only this user may read and
    // write, tmp.<10 random characters><suffix>; null when none could be made
    public static byte[]? MakeTemporaryFile(IReadOnlyList<ReadOnlyMemory<byte>> environment, string suffix)
    {
        byte[] directory = HereString.TemporaryDirectory(environment);

        return MakeTemporary(directory: directory, suffix: suffix, directoryWanted: false);
    }

    // mktemp in a given directory, -d for a directory (mode 0700) instead of a file
    public static byte[]? MakeTemporary(ReadOnlySpan<byte> directory, string suffix, bool directoryWanted)
    {
        for (int attempt = 0; attempt < ATTEMPTS; ++attempt)
        {
            byte[] path = [.. directory, .. "/tmp."u8, .. RandomName(), .. Encoding.UTF8.GetBytes(suffix)];
            int error = directoryWanted ? MakeDirectory(path) : MakeFile(path);

            if (error == 0)
            {
                return path;
            }

            if (error != EXISTS)
            {
                return null;
            }
        }

        return null;
    }

    // rm -f <path>: whether nothing is left there (a directory is never removed)
    public static bool Remove(ReadOnlySpan<byte> path)
    {
        return ShellSteps.RemoveForced(path) is null;
    }

    // mkdir -p <directory>: whether it is there now
    public static bool MakeDirectoryParents(ReadOnlySpan<byte> directory)
    {
        return ShellSteps.MakeDirectoryParents(directory) is null;
    }

    // touch <path>: whether it is there with its times set to now
    public static bool Touch(ReadOnlySpan<byte> path)
    {
        return ShellSteps.Touch(path) is null;
    }

    // $(cat <path> 2>/dev/null): the content, NULs and trailing newlines dropped; empty when it cannot be read
    public static byte[] ReadText(ReadOnlySpan<byte> path)
    {
        return CommandSubstitution.Text(UnixFiles.ReadAsCat(Encoding.UTF8.GetString(path)));
    }

    private static int MakeFile(byte[] path)
    {
        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: CREATE_NEW,
            mode: (int)PRIVATE_FILE,
            error: out int error
        );

        if (descriptor < 0)
        {
            return error;
        }

        _ = UnixFiles.CloseDescriptor(descriptor);

        return 0;
    }

    private static int MakeDirectory(byte[] path)
    {
        return UnixFiles.MakeDirectoryAt(directory: UnixFiles.WorkingDirectory, path: path, mode: PRIVATE_DIRECTORY);
    }

    private static byte[] RandomName()
    {
        byte[] name = new byte[NAME_LENGTH];

        for (int i = 0; i < name.Length; ++i)
        {
            name[i] = (byte)NAME_CHARACTERS[RandomNumberGenerator.GetInt32(NAME_CHARACTERS.Length)];
        }

        return name;
    }
}
