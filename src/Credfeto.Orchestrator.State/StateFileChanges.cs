using System;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Credfeto.Orchestrator.State;

// The lib/state writes that change a file where it is rather than replace it: touch of a marker, rm -f of a state file
// and >> of a session-denials line. Each is the system call the shell command makes, on the same path; anything the
// tool cannot be sure to leave as the command would is refused before anything changes, and bash does it.
[SupportedOSPlatform("linux")]
public static class StateFileChanges
{
    // touch <path>: a new empty file with the umask's mode, or an existing regular file's times set to now
    public static void Touch(string path)
    {
        RequireDirectory(path);
        UnixFileStatus? existing = UnixFiles.Status(path);

        if (existing is not { } file)
        {
            CreateEmpty(path);

            return;
        }

        if (!file.IsRegularFile)
        {
            throw new StateRefusedException($"{path} is not a regular file, which touch follows or leaves as it is");
        }

        int error = UnixFiles.TouchTimes(path);

        if (error != 0)
        {
            throw new StateRefusedException(
                $"cannot set the times of {path}, so neither can touch: " + Describe(error)
            );
        }
    }

    // rm -f <path>: nothing there (or a part of the path that is not a directory) is done; a directory is left to rm,
    // which refuses it; anything else is unlinked, and a failed unlink changed nothing
    public static void Remove(string path)
    {
        UnixFileStatus? existing = UnixFiles.StatusForRemoval(path);

        if (existing is not { } file)
        {
            return;
        }

        if (file.IsDirectory)
        {
            throw new StateRefusedException($"{path} is a directory, which rm refuses with its own message");
        }

        int error = UnixFiles.Remove(path);

        if (error != 0)
        {
            throw new StateRefusedException($"cannot remove {path}, so neither can rm: " + Describe(error));
        }
    }

    // printf ... >> <path>: one O_APPEND write, to a new file with the umask's mode or the end of a regular file
    public static void Append(string path, ReadOnlySpan<byte> content)
    {
        RequireDirectory(path);

        if (UnixFiles.Status(path) is { IsRegularFile: false })
        {
            throw new StateRefusedException($"{path} is not a regular file, which >> follows or writes into");
        }

        int error = UnixFiles.Append(path: path, content: content, out int written);

        if (error == 0)
        {
            return;
        }

        if (written == 0)
        {
            throw new StateRefusedException($"cannot append to {path}, so neither can bash: " + Describe(error));
        }

        throw new IOException($"appending to {path} stopped after {written} bytes: " + Describe(error));
    }

    // bash makes the directory (mkdir -p) before it writes
    public static void RequireDirectory(string path)
    {
        string directory = path[..(path.AsSpan().LastIndexOf('/') + 1)];

        if (!Directory.Exists(directory))
        {
            throw new StateRefusedException($"no directory {directory} yet: bash makes it");
        }
    }

    private static void CreateEmpty(string path)
    {
        try
        {
            // No mode given, so the umask decides it, as for the file touch creates
            using SafeFileHandle handle = File.OpenHandle(
                path: path,
                mode: FileMode.CreateNew,
                access: FileAccess.Write,
                share: FileShare.None
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new StateRefusedException(
                message: $"cannot make {path}, so neither can touch: {exception.Message}",
                innerException: exception
            );
        }
    }

    private static string Describe(int error)
    {
        return UnixFiles.Describe(error);
    }
}
