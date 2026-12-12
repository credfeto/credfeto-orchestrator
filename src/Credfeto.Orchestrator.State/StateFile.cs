using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.State;

// How lib/state looks at a state file: [ -f ], reading it whole and grep
public static class StateFile
{
    // bash [ -f path ]: stat(2), so a regular file or a link that ends at one; a directory, FIFO, device or dangling
    // link is not, nor is anything behind a directory that cannot be searched
    public static bool IsRegularFile(string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the state files are only read on Linux");
        }

        return UnixFiles.IsRegularFileFollowingLinks(path);
    }

    // $(cat path 2>/dev/null): what cat printed, which is nothing for a file that cannot be read or has gone, and
    // what was read before a read error
    public static byte[] ReadAsCat(string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the state files are only read on Linux");
        }

        return UnixFiles.ReadAsCat(path);
    }

    // As ReadAsCat; failed says whether cat failed (the file could not be opened, or a read failed), as
    // value=$(cat path 2>/dev/null) || return 1 asks
    public static byte[] ReadAsCat(string path, out bool failed)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the state files are only read on Linux");
        }

        return UnixFiles.ReadAsCat(path: path, failed: out failed);
    }

    // What jq -R reads of path (UnixFiles.ReadAsJq): error is strerror's text for the open or read that failed, null
    // when none did
    public static byte[] ReadAsJq(string path, out string? error, out bool opened)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the state files are only read on Linux");
        }

        byte[] content = UnixFiles.ReadAsJq(path: path, error: out int errno, opened: out opened);
        error = errno == 0 ? null : UnixFiles.Describe(errno);

        return content;
    }

    // grep's lines of path (StateGrep): nothing for a file it cannot open
    public static List<byte[]> GrepDigitLines(string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the state files are only read on Linux");
        }

        byte[] content = UnixFiles.ReadAsGrep(path: path, failed: out bool failed, hole: out bool hole);

        return StateGrep.DigitLines(content: content, failed: failed, hole: hole);
    }

    // A file bash could not read (or that went away) is refused: bash then gives its own answer and message
    public static async ValueTask<byte[]> ReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllBytesAsync(path: path, cancellationToken: cancellationToken);
        }
        catch (IOException exception)
        {
            throw Unreadable(path: path, exception: exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw Unreadable(path: path, exception: exception);
        }
    }

    private static StateRefusedException Unreadable(string path, Exception exception)
    {
        return new(message: "cannot read " + path + ": " + exception.Message, innerException: exception);
    }
}
