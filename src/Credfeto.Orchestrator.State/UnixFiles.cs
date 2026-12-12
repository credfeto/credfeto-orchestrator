using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State;

// lstat(2) through statx(2), whose buffer has the same layout on every architecture, and the system calls touch, rm,
// >>, mkdir, chmod, rmdir and ln -s make that .NET has no API for: setting a file's times to now without following a
// link, removing a name, appending through O_APPEND, making a directory with the umask's mode, setting permission
// bits, removing an empty directory and making a symbolic link, each returning 0 or the errno it failed with, and the
// effective user and access checks, and stat(2), read(2) and lseek(2) for [ -f ], cat and grep. One class, so the
// generated LibraryImport source holds one type.
[SupportedOSPlatform("linux")]
public static partial class UnixFiles
{
    private const int CURRENT_DIRECTORY = -100;
    private const int DO_NOT_FOLLOW_LINKS = 0x100;

    // STATX_TYPE, STATX_MODE, STATX_NLINK, STATX_UID and STATX_GID
    private const uint WANTED = 0x1F;

    // STATX_TYPE
    private const uint WANTED_TYPE = 0x1;

    // STATX_MODE
    private const uint WANTED_MODE = 0x2;

    // statx with no flags follows a link at the path, as stat(2) does
    private const int FOLLOW_LINKS = 0;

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

    // O_RDONLY | O_NONBLOCK | O_CLOEXEC: O_NONBLOCK changes nothing for a regular file, and keeps a FIFO put in its
    // place after the caller looked from blocking the open or a read
    private const int READ_FLAGS = 0x0 | 0x800 | 0x80000;

    private const int READ_CHUNK = 65536;

    // GNU grep 3.12 reads a file 96 KiB at a time (probed with an LD_PRELOAD read(2) logger on tmpfs and xfs)
    private const int GREP_CHUNK = 98304;

    // lseek's SEEK_HOLE
    private const int SEEK_HOLE = 4;

    // 0777, as mkdir makes a directory: the umask takes away from it
    private const uint NEW_DIRECTORY_MODE = 0x1FF;

    // AT_EACCESS: faccessat checks as the effective user, as the system calls the tool goes on to make do
    private const int EFFECTIVE_ACCESS = 0x200;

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

    // stat(2), which follows links, as bash's [ -f path ] asks it: whether the path ends at a regular file. Any
    // failure (nothing there, a dangling link or a loop of links, a directory on the way that cannot be searched or a
    // part that is not a directory) is no, as it is for [ -f ]
    public static bool IsRegularFileFollowingLinks(string path)
    {
        Span<byte> buffer = stackalloc byte[BUFFER_SIZE];

        return Statx(directory: CURRENT_DIRECTORY, path: path, flags: FOLLOW_LINKS, mask: WANTED_TYPE, buffer: buffer)
                == 0
            && new UnixFileStatus(
                Mode: MemoryMarshal.Read<ushort>(buffer[MODE_OFFSET..]),
                Links: 0,
                Owner: 0,
                Group: 0
            ).IsRegularFile;
    }

    // stat(2), following links: the file's type and permission bits, null when it cannot be looked at (nothing there,
    // a dangling link or a loop of links, a directory on the way that cannot be searched)
    public static uint? ModeFollowingLinks(string path)
    {
        Span<byte> buffer = stackalloc byte[BUFFER_SIZE];

        int result = Statx(
            directory: CURRENT_DIRECTORY,
            path: path,
            flags: FOLLOW_LINKS,
            mask: WANTED_TYPE | WANTED_MODE,
            buffer: buffer
        );

        return result == 0 ? MemoryMarshal.Read<ushort>(buffer[MODE_OFFSET..]) : null;
    }

    // What cat path 2>/dev/null prints: every byte read before the end of the file or the first read error, or
    // nothing when the file cannot be opened (no permission, gone)
    public static byte[] ReadAsCat(string path)
    {
        return ReadAsCat(path: path, failed: out _);
    }

    // As ReadAsCat; failed says whether cat would have failed (the file could not be opened, or a read failed)
    public static byte[] ReadAsCat(string path, out bool failed)
    {
        return ReadWhole(path: path, chunk: READ_CHUNK, failed: out failed, holeAfter: -1, hole: out _);
    }

    // What grep reads of a file: every byte read, in GREP_CHUNK reads, before the end of the file or the first read
    // error (failed), or nothing when it cannot be opened (failed too). hole says whether, as grep looks after its
    // first read of a file longer than that read, lseek(SEEK_HOLE) finds a hole in the file after GREP_CHUNK bytes.
    public static byte[] ReadAsGrep(string path, out bool failed, out bool hole)
    {
        return ReadWhole(path: path, chunk: GREP_CHUNK, failed: out failed, holeAfter: GREP_CHUNK, hole: out hole);
    }

    // What jq reads of a file through fopen and fgets: every byte read before the end of the file or the first read
    // error. error is the errno open(2) (opened false) or read(2) failed with, 0 when neither failed.
    public static byte[] ReadAsJq(string path, out int error, out bool opened)
    {
        byte[] content = ReadWhole(
            path: path,
            chunk: READ_CHUNK,
            failed: out _,
            holeAfter: -1,
            hole: out _,
            error: out error,
            opened: out opened
        );

        return content;
    }

    private static byte[] ReadWhole(string path, int chunk, out bool failed, long holeAfter, out bool hole)
    {
        return ReadWhole(
            path: path,
            chunk: chunk,
            failed: out failed,
            holeAfter: holeAfter,
            hole: out hole,
            error: out _,
            opened: out _
        );
    }

    private static byte[] ReadWhole(
        string path,
        int chunk,
        out bool failed,
        long holeAfter,
        out bool hole,
        out int error,
        out bool opened
    )
    {
        hole = false;
        int descriptor = Open(path: path, flags: READ_FLAGS, mode: 0);

        if (descriptor < 0)
        {
            failed = true;
            error = Marshal.GetLastPInvokeError();
            opened = false;

            return [];
        }

        opened = true;

        try
        {
            ArrayBufferWriter<byte> content = new();

            while (true)
            {
                Span<byte> buffer = content.GetSpan(chunk)[..chunk];
                nint count = Read(descriptor: descriptor, buffer: buffer, length: buffer.Length);

                if (count < 0 && Marshal.GetLastPInvokeError() == INTERRUPTED)
                {
                    continue;
                }

                if (count <= 0)
                {
                    failed = count < 0;
                    error = failed ? Marshal.GetLastPInvokeError() : 0;
                    hole = holeAfter >= 0 && HasHoleAfter(descriptor: descriptor, offset: holeAfter, size: content);

                    return content.WrittenSpan.ToArray();
                }

                content.Advance((int)count);
            }
        }
        finally
        {
            _ = Close(descriptor);
        }
    }

    // grep's file_must_have_nulls: a file longer than offset whose next hole from offset starts before its end
    private static bool HasHoleAfter(int descriptor, long offset, ArrayBufferWriter<byte> size)
    {
        if (size.WrittenCount <= offset)
        {
            return false;
        }

        long start = Seek(descriptor: descriptor, offset: offset, whence: SEEK_HOLE);

        return start >= 0 && start < size.WrittenCount;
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

    // mkdir(path, 0777)
    public static int MakeDirectory(string path)
    {
        return Result(CreateDirectory(path: path, mode: NEW_DIRECTORY_MODE));
    }

    // chmod(path, mode), which follows a link at the path
    public static int SetMode(string path, uint mode)
    {
        return Result(ChangeMode(path: path, mode: mode));
    }

    // rmdir(path)
    public static int RemoveDirectory(string path)
    {
        return Result(DeleteDirectory(path));
    }

    // symlink(target, path)
    public static int MakeSymbolicLink(string target, string path)
    {
        return Result(CreateSymbolicLink(target: target, path: path));
    }

    public static uint EffectiveUser()
    {
        return EffectiveUserId();
    }

    // faccessat(AT_FDCWD, path, access, AT_EACCESS) == 0: access is R_OK (4), W_OK (2) and X_OK (1) added together
    public static bool IsAccessible(string path, int access)
    {
        return AccessAt(directory: CURRENT_DIRECTORY, path: path, access: access, flags: EFFECTIVE_ACCESS) == 0;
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

    [LibraryImport("libc", EntryPoint = "read", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint Read(int descriptor, Span<byte> buffer, nint length);

    [LibraryImport("libc", EntryPoint = "lseek", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial long Seek(int descriptor, long offset, int whence);

    [LibraryImport("libc", EntryPoint = "write", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint Write(int descriptor, ReadOnlySpan<byte> buffer, nint length);

    [LibraryImport("libc", EntryPoint = "mkdir", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int CreateDirectory(string path, uint mode);

    [LibraryImport("libc", EntryPoint = "chmod", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ChangeMode(string path, uint mode);

    [LibraryImport("libc", EntryPoint = "rmdir", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int DeleteDirectory(string path);

    [LibraryImport("libc", EntryPoint = "symlink", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int CreateSymbolicLink(string target, string path);

    // SetLastError only so the generator writes a stub here rather than a bare DllImport (CA1060); geteuid never fails
    [LibraryImport("libc", EntryPoint = "geteuid", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial uint EffectiveUserId();

    [LibraryImport("libc", EntryPoint = "faccessat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int AccessAt(int directory, string path, int access, int flags);

    [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Close(int descriptor);
}
