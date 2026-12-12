using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.State;

// How lib/state looks at a state file: [ -f ] and reading it whole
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
