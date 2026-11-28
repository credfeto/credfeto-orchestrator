using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State;

// lstat(2) through statx(2), whose buffer has the same layout on every architecture, and the system calls touch, rm and
// >> make that .NET has no API for: setting a file's times to now without following a link, removing a name, and
// appending through O_APPEND, each returning 0 or the errno it failed with. One class, so the generated LibraryImport
// source holds one type.
[SupportedOSPlatform("linux")]
public static partial class UnixFiles
{
    private const int CURRENT_DIRECTORY = -100;
    private const int DO_NOT_FOLLOW_LINKS = 0x100;

    // STATX_TYPE, STATX_MODE, STATX_NLINK, STATX_UID and STATX_GID
    private const uint WANTED = 0x1F;

    private const int NOT_FOUND = 2;
    private const int NOT_A_DIRECTORY = 20;

    // struct statx: stx_nlink at 16, stx_uid at 20, stx_gid at 24 and stx_mode at 28, 256 bytes in all
    private const int BUFFER_SIZE = 256;
    private const int LINKS_OFFSET = 16;
    private const int OWNER_OFFSET = 20;
    private const int GROUP_OFFSET = 24;
    private const int MODE_OFFSET = 28;

    // O_WRONLY | O_CREAT | O_APPEND | O_NOFOLLOW | O_CLOEXEC
    private const int APPEND_FLAGS = 0x1 | 0x40 | 0x400 | 0x20000 | 0x80000;

    // 0666, as >> creates a file: the umask takes away from it
    private const int NEW_FILE_MODE = 0x1B6;

    private const int INTERRUPTED = 4;

    // null when nothing is at the path (a dangling link is something); refused when the path cannot be looked at (a
    // directory on the way that cannot be searched, or a part of it that is not a directory)
    public static UnixFileStatus? Status(string path)
    {
        return Status(path: path, notADirectoryIsMissing: false);
    }

    // As Status, except that a part of the path that is not a directory also means nothing is there, as rm -f takes it
    public static UnixFileStatus? StatusForRemoval(string path)
    {
        return Status(path: path, notADirectoryIsMissing: true);
    }

    private static UnixFileStatus? Status(string path, bool notADirectoryIsMissing)
    {
        Span<byte> buffer = stackalloc byte[BUFFER_SIZE];

        if (
            Statx(directory: CURRENT_DIRECTORY, path: path, flags: DO_NOT_FOLLOW_LINKS, mask: WANTED, buffer: buffer)
            == 0
        )
        {
            return new(
                Mode: MemoryMarshal.Read<ushort>(buffer[MODE_OFFSET..]),
                Links: MemoryMarshal.Read<uint>(buffer[LINKS_OFFSET..]),
                Owner: MemoryMarshal.Read<uint>(buffer[OWNER_OFFSET..]),
                Group: MemoryMarshal.Read<uint>(buffer[GROUP_OFFSET..])
            );
        }

        int error = Marshal.GetLastPInvokeError();

        return error == NOT_FOUND || notADirectoryIsMissing && error == NOT_A_DIRECTORY
            ? null
            : throw new StateRefusedException($"cannot look at {path}: {Marshal.GetPInvokeErrorMessage(error)}");
    }

    // utimensat(AT_FDCWD, path, NULL, AT_SYMLINK_NOFOLLOW): both times now, as touch sets them
    public static int TouchTimes(string path)
    {
        return Result(
            SetTimes(directory: CURRENT_DIRECTORY, path: path, times: IntPtr.Zero, flags: DO_NOT_FOLLOW_LINKS)
        );
    }

    public static int Remove(string path)
    {
        return Result(Unlink(path));
    }

    // One write(2) of content at the end of the file, made with the umask's mode when it is not there; a link at the
    // path fails (ELOOP), as the caller refuses links before this. written says how many bytes reached the file.
    public static int Append(string path, ReadOnlySpan<byte> content, out int written)
    {
        written = 0;
        int descriptor = Open(path: path, flags: APPEND_FLAGS, mode: NEW_FILE_MODE);

        if (descriptor < 0)
        {
            return Marshal.GetLastPInvokeError();
        }

        try
        {
            while (written < content.Length)
            {
                nint count = Write(
                    descriptor: descriptor,
                    buffer: content[written..],
                    length: content.Length - written
                );

                if (count < 0)
                {
                    int error = Marshal.GetLastPInvokeError();

                    if (error != INTERRUPTED)
                    {
                        return error;
                    }

                    continue;
                }

                written += (int)count;
            }

            return 0;
        }
        finally
        {
            _ = Close(descriptor);
        }
    }

    public static string Describe(int error)
    {
        return Marshal.GetPInvokeErrorMessage(error);
    }

    private static int Result(int returned)
    {
        return returned == 0 ? 0 : Marshal.GetLastPInvokeError();
    }

    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Statx(int directory, string path, int flags, uint mask, Span<byte> buffer);

    [LibraryImport("libc", EntryPoint = "utimensat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetTimes(int directory, string path, IntPtr times, int flags);

    [LibraryImport("libc", EntryPoint = "unlink", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Unlink(string path);

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Open(string path, int flags, int mode);

    [LibraryImport("libc", EntryPoint = "write", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint Write(int descriptor, ReadOnlySpan<byte> buffer, nint length);

    [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Close(int descriptor);
}
