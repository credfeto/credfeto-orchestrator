using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.Podman;

// The libc calls the container run needs: putting /dev/null on this process's stdin once the arguments are read, so
// timeout and podman inherit it as bash gives it them, and SIGTERM for timeout (.NET's Process.Kill sends SIGKILL).
// One class, so the generated LibraryImport source holds one type.
[SupportedOSPlatform("linux")]
internal static partial class NativeMethods
{
    private const int STANDARD_INPUT = 0;
    private const int O_RDONLY = 0;
    private const int O_CLOEXEC = 0x80000;
    private const int SIGTERM = 15;

    // Makes /dev/null this process's stdin; false when it could not be opened or put there
    public static bool ReplaceStandardInputWithNull()
    {
        int descriptor = Open(path: "/dev/null", flags: O_RDONLY | O_CLOEXEC);

        if (descriptor < 0)
        {
            return false;
        }

        bool replaced = Duplicate(oldDescriptor: descriptor, newDescriptor: STANDARD_INPUT) == STANDARD_INPUT;
        _ = Close(descriptor);

        return replaced;
    }

    // A process already gone (ESRCH) is passed over: it has ended, which is all SIGTERM asks
    public static void Terminate(int pid)
    {
        _ = Kill(pid: pid, signal: SIGTERM);
    }

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "dup2", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Duplicate(int oldDescriptor, int newDescriptor);

    [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Close(int descriptor);

    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Kill(int pid, int signal);
}
