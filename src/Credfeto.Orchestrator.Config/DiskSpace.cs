using System;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Config;

// disk_space_available_kb (lib/core) took ${WORK:-$HOME}, or HOME when that was not a directory ([ -d ] follows links),
// and printed the Available column of df -k for it (awk 'NR==2{print $4}'). GNU df asks statvfs(2) about the path it
// is given and shows f_bavail blocks of f_frsize bytes (f_bsize when f_frsize is 0) in KiB, rounded up; a count with
// its top bit set shows as "-N" or "-", which check_disk_space took as unreadable, as it took no row at all (df
// failing: nothing at the path, an empty path).
[SupportedOSPlatform("linux")]
public static class DiskSpace
{
    private const ulong KIBIBYTE = 1024;

    private const ulong TOP_BIT = 1UL << 63;

    // The path df was asked about: WORK when it is set and a directory, else HOME
    public static string CheckPath(string work, string home)
    {
        string path = work.Length != 0 ? work : home;

        return ShellDirectorySteps.IsDirectory(Encoding.UTF8.GetBytes(path)) ? path : home;
    }

    // df -k's Available column for the file system holding path, or null when df showed no number there
    public static string? AvailableKibibytes(string path)
    {
        return UnixFiles.FileSystemSpace(
            path: Encoding.UTF8.GetBytes(path),
            blockSize: out ulong blockSize,
            available: out ulong available
        )
            ? Kibibytes(blockSize: blockSize, available: available)
            : null;
    }

    // available blocks of blockSize bytes in KiB, rounded up as df rounds (human_ceiling), exactly; null for a count
    // with its top bit set, which df shows as negative or unknown
    public static string? Kibibytes(ulong blockSize, ulong available)
    {
        if ((available & TOP_BIT) != 0)
        {
            return null;
        }

        UInt128 bytes = (UInt128)available * blockSize;

        return ((bytes + (KIBIBYTE - 1)) / KIBIBYTE).ToString(CultureInfo.InvariantCulture);
    }
}
