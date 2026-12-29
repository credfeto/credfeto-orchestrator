using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The small file and time steps the tick once ran as coreutils commands (sleep, mktemp, rm -f, mkdir -p, touch and
// cat), done in this process (slice 129 of 141 of #252): no command is looked up or started for them. The sleep is a
// delay on the caller's TimeProvider and cat an asynchronous read; mktemp, rm, mkdir and touch are single system calls
// with no asynchronous form, so they stay synchronous
[SupportedOSPlatform("linux")]
public static class LocalSteps
{
    // O_RDWR | O_CREAT | O_EXCL | O_CLOEXEC
    private const int CREATE_NEW = 0x2 | 0x40 | 0x80 | 0x80000;

    // EEXIST
    private const int EXISTS = 17;

    private const uint PRIVATE_FILE = 0x180;

    private const uint PRIVATE_DIRECTORY = 0x1C0;

    private const int NAME_LENGTH = 10;

    // As many names as mktemp tries before it gives up
    private const int ATTEMPTS = 100;

    // cat's read size
    private const int READ_CHUNK = 128 * 1024;

    private const string NAME_CHARACTERS = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    // sleep <seconds>: a delay on the time provider's clock; nothing for none
    public static ValueTask PauseAsync(int seconds, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (seconds <= 0)
        {
            return ValueTask.CompletedTask;
        }

        return new(
            Task.Delay(
                delay: TimeSpan.FromSeconds(seconds),
                timeProvider: timeProvider,
                cancellationToken: cancellationToken
            )
        );
    }

    // sleep <seconds> for a plain decimal number of seconds; anything else sleeps not at all
    public static ValueTask PauseAsync(
        ReadOnlyMemory<byte> seconds,
        TimeProvider timeProvider,
        CancellationToken cancellationToken
    )
    {
        return PullRequestRead.Plain(text: seconds.Span, value: out int value)
            ? PauseAsync(seconds: value, timeProvider: timeProvider, cancellationToken: cancellationToken)
            : ValueTask.CompletedTask;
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

    // $(cat <path> 2>/dev/null): the content, NULs and trailing newlines dropped; empty when it cannot be opened, what
    // was read before the error when a read fails
    public static async ValueTask<byte[]> ReadTextAsync(ReadOnlyMemory<byte> path, CancellationToken cancellationToken)
    {
        using MemoryStream content = new();

        try
        {
            await using FileStream file = new(
                path: Encoding.UTF8.GetString(path.Span),
                options: new FileStreamOptions
                {
                    Mode = FileMode.Open,
                    Access = FileAccess.Read,
                    Share = FileShare.ReadWrite | FileShare.Delete,
                    Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                    BufferSize = 0,
                }
            );
            await file.CopyToAsync(destination: content, bufferSize: READ_CHUNK, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // cat prints what it read before the error, and nothing when the file cannot be opened
        }

        return CommandSubstitution.Text(content.GetBuffer().AsSpan(start: 0, length: (int)content.Length));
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
