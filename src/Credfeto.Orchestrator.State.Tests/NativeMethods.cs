using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State.Tests;

// What the fixtures need that .NET has no API for: the umask, hard links, FIFOs, and modes set on a name that is not
// UTF-8
[SupportedOSPlatform("linux")]
internal static partial class NativeMethods
{
    // Sets the process umask, returning the one it replaces
    public static int SetUmask(int mask)
    {
        return Umask(mask);
    }

    public static void HardLink(string existing, string path)
    {
        if (Link(existing: existing, path: path) != 0)
        {
            throw new IOException("link " + path + " failed: " + Errno());
        }
    }

    public static void Fifo(string path)
    {
        if (MakeFifo(path: path, mode: 0x1A4) != 0)
        {
            throw new IOException("mkfifo " + path + " failed: " + Errno());
        }
    }

    public static void HardLink(byte[] existing, byte[] path)
    {
        if (LinkBytes(existing: [.. existing, 0], path: [.. path, 0]) != 0)
        {
            throw new IOException("link " + PrintfEscapes.Encode(path) + " failed: " + Errno());
        }
    }

    public static void Fifo(byte[] path)
    {
        if (MakeFifoBytes(path: [.. path, 0], mode: 0x1A4) != 0)
        {
            throw new IOException("mkfifo " + PrintfEscapes.Encode(path) + " failed: " + Errno());
        }
    }

    // chmod as the bats harness runs it while building a case: a failure (a directory on the way that a mode set
    // before took search permission from) leaves the path as it was
    public static void ChangeModeIfAllowed(byte[] path, int mode)
    {
        _ = ChangeModeBytes(path: [.. path, 0], mode: mode);
    }

    public static void ChangeMode(byte[] path, int mode)
    {
        if (ChangeModeBytes(path: [.. path, 0], mode: mode) != 0)
        {
            throw new IOException("chmod " + PrintfEscapes.Encode(path) + " failed: " + Errno());
        }
    }

    private static string Errno()
    {
        return Marshal.GetLastPInvokeError().ToString(CultureInfo.InvariantCulture);
    }

    [LibraryImport("libc", EntryPoint = "umask")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Umask(int mask);

    [LibraryImport("libc", EntryPoint = "link", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Link(string existing, string path);

    [LibraryImport("libc", EntryPoint = "mkfifo", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int MakeFifo(string path, int mode);

    [LibraryImport("libc", EntryPoint = "link", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int LinkBytes(byte[] existing, byte[] path);

    [LibraryImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int MakeFifoBytes(byte[] path, int mode);

    [LibraryImport("libc", EntryPoint = "chmod", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ChangeModeBytes(byte[] path, int mode);
}
