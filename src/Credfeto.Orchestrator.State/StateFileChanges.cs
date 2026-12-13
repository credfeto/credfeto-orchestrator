using System;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Credfeto.Orchestrator.State;

// The lib/state write that changes a file where it is rather than replace it: >> of a session-denials line. Each is
// the system call the shell command makes, on the same path; anything the tool cannot be sure to leave as the command
// would is refused before anything changes, and bash does it.
[SupportedOSPlatform("linux")]
public static class StateFileChanges
{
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

    private static string Describe(int error)
    {
        return UnixFiles.Describe(error);
    }
}
