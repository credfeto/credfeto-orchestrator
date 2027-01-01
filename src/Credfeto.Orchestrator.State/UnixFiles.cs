using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State;

// The system calls of the shell steps that .NET has no API for (statx(2), whose buffer has the same layout on every
// architecture, openat, mkdirat, unlinkat, renameat2, fchmodat, rmdir, symlinkat, the times, umask, the working
// directory and directory reading), each on a byte path and returning 0 or the errno it failed with, and stat(2),
// read(2) and lseek(2) for [ -f ], cat and grep. One class, so the generated LibraryImport source holds one type.
[SupportedOSPlatform("linux")]
public static partial class UnixFiles
{
    // AT_FDCWD
    public const int WorkingDirectory = -100;

    // AT_SYMLINK_NOFOLLOW
    public const int NoFollow = 0x100;

    // AT_EMPTY_PATH: the call is about the descriptor itself
    public const int EmptyPath = 0x1000;

    // AT_EACCESS
    public const int EffectiveAccess = 0x200;

    // STATX_BASIC_STATS
    private const uint BASIC_STATS = 0x7FF;

    private const int EMPTY_PATH = 0x1000;

    // fcntl's F_GETFL and F_SETFL
    private const int GET_FLAGS = 3;
    private const int SET_FLAGS = 4;

    private const int READ_LINK_START = 256;

    // struct dirent64: d_ino (8), d_off (8), d_reclen (2), d_type (1), then d_name
    private const int DIRECTORY_ENTRY_NAME_OFFSET = 19;

    private const int CURRENT_DIRECTORY = -100;
    private const int DO_NOT_FOLLOW_LINKS = 0x100;

    // STATX_TYPE
    private const uint WANTED_TYPE = 0x1;

    // STATX_MODE
    private const uint WANTED_MODE = 0x2;

    // statx with no flags follows a link at the path, as stat(2) does
    private const int FOLLOW_LINKS = 0;

    // struct statx: stx_mode at 28, 256 bytes in all
    private const int BUFFER_SIZE = 256;
    private const int MODE_OFFSET = 28;

    // S_IFMT and S_IFREG
    private const uint TYPE_BITS = 0xF000;
    private const uint REGULAR_FILE = 0x8000;

    // getcwd's first buffer, doubled while it says ERANGE
    private const int WORKING_DIRECTORY_START = 4096;
    private const int RANGE = 34;

    // O_WRONLY | O_CREAT | O_APPEND | O_NOFOLLOW | O_CLOEXEC

    // 0666, as >> creates a file: the umask takes away from it

    private const int INTERRUPTED = 4;

    // O_RDONLY | O_NONBLOCK | O_CLOEXEC: O_NONBLOCK changes nothing for a regular file, and keeps a FIFO put in its
    // place after the caller looked from blocking the open or a read
    private const int READ_FLAGS = 0x0 | 0x800 | 0x80000;

    private const int READ_CHUNK = 65536;

    // GNU grep 3.12 reads a file 96 KiB at a time (probed with an LD_PRELOAD read(2) logger on tmpfs and xfs)
    private const int GREP_CHUNK = 98304;

    // lseek's SEEK_HOLE
    private const int SEEK_HOLE = 4;

    // struct statvfs on 64-bit Linux (glibc): f_bsize at 0, f_frsize at 8, f_bavail at 32, 112 bytes in all; the
    // buffer leaves room to spare
    private const int FILE_SYSTEM_BUFFER_SIZE = 256;
    private const int FRAGMENT_SIZE_OFFSET = 8;
    private const int AVAILABLE_OFFSET = 32;

    // 0777, as mkdir makes a directory: the umask takes away from it
    private const uint NEW_DIRECTORY_MODE = 0x1FF;

    // stat(2), which follows links, as bash's [ -f path ] asks it: whether the path ends at a regular file. Any
    // failure (nothing there, a dangling link or a loop of links, a directory on the way that cannot be searched or a
    // part that is not a directory) is no, as it is for [ -f ]
    public static bool IsRegularFileFollowingLinks(string path)
    {
        Span<byte> buffer = stackalloc byte[BUFFER_SIZE];

        return Statx(directory: CURRENT_DIRECTORY, path: path, flags: FOLLOW_LINKS, mask: WANTED_TYPE, buffer: buffer)
                == 0
            && (MemoryMarshal.Read<ushort>(buffer[MODE_OFFSET..]) & TYPE_BITS) == REGULAR_FILE;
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

    // As ReadAsGrep, with the errno the open (opened false) or the read that failed gave, 0 when neither failed
    public static byte[] ReadAsGrep(string path, out bool failed, out bool hole, out int error, out bool opened)
    {
        return ReadWhole(
            path: path,
            chunk: GREP_CHUNK,
            failed: out failed,
            holeAfter: GREP_CHUNK,
            hole: out hole,
            error: out error,
            opened: out opened
        );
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

    public static uint EffectiveUser()
    {
        return EffectiveUserId();
    }

    public static uint RealUser()
    {
        return RealUserId();
    }

    public static string Describe(int error)
    {
        return Marshal.GetPInvokeErrorMessage(error);
    }

    private static int Result(int returned)
    {
        return returned == 0 ? 0 : Marshal.GetLastPInvokeError();
    }

    // The calls of the shell steps (ShellSteps), each on a NUL-terminated byte path relative to a directory
    // descriptor (AT_FDCWD for the working directory), so a name that is not UTF-8 reaches the kernel as it is

    // statx(directory, path, flags, STATX_BASIC_STATS): null and the errno when it fails
    public static ShellFileStatus? StatusAt(int directory, ReadOnlySpan<byte> path, bool follow, out int error)
    {
        Span<byte> buffer = stackalloc byte[BUFFER_SIZE];
        int result = StatxBytes(
            directory: directory,
            path: Terminated(path),
            flags: follow ? FOLLOW_LINKS : DO_NOT_FOLLOW_LINKS,
            mask: BASIC_STATS,
            buffer: buffer
        );

        if (result != 0)
        {
            error = Marshal.GetLastPInvokeError();

            return null;
        }

        error = 0;

        return ShellFileStatus.From(buffer);
    }

    // fstat of an open descriptor, through statx(fd, "", AT_EMPTY_PATH)
    public static ShellFileStatus? StatusOf(int descriptor, out int error)
    {
        Span<byte> buffer = stackalloc byte[BUFFER_SIZE];
        int result = StatxBytes(
            directory: descriptor,
            path: [0],
            flags: EMPTY_PATH | DO_NOT_FOLLOW_LINKS,
            mask: BASIC_STATS,
            buffer: buffer
        );

        if (result != 0)
        {
            error = Marshal.GetLastPInvokeError();

            return null;
        }

        error = 0;

        return ShellFileStatus.From(buffer);
    }

    // openat(2): the descriptor, or -1 and the errno
    public static int OpenAt(int directory, ReadOnlySpan<byte> path, int flags, int mode, out int error)
    {
        int descriptor = OpenAtBytes(directory: directory, path: Terminated(path), flags: flags, mode: mode);
        error = descriptor < 0 ? Marshal.GetLastPInvokeError() : 0;

        return descriptor;
    }

    // mkdirat(2)
    public static int MakeDirectoryAt(int directory, ReadOnlySpan<byte> path, uint mode)
    {
        return Result(MakeDirectoryAtBytes(directory: directory, path: Terminated(path), mode: mode));
    }

    // unlinkat(2)
    public static int RemoveAt(int directory, ReadOnlySpan<byte> path, int flags)
    {
        return Result(UnlinkAtBytes(directory: directory, path: Terminated(path), flags: flags));
    }

    // renameat2(2)
    public static int RenameAt(
        int fromDirectory,
        ReadOnlySpan<byte> from,
        int toDirectory,
        ReadOnlySpan<byte> to,
        uint flags
    )
    {
        return Result(
            RenameAtBytes(
                fromDirectory: fromDirectory,
                from: Terminated(from),
                toDirectory: toDirectory,
                to: Terminated(to),
                flags: flags
            )
        );
    }

    // faccessat(2) with the given flags (AT_EMPTY_PATH asks about the descriptor itself)
    public static int AccessAt(int directory, ReadOnlySpan<byte> path, int access, int flags)
    {
        return Result(AccessAtBytes(directory: directory, path: Terminated(path), access: access, flags: flags));
    }

    // futimens(fd, NULL): both times now
    public static int SetTimesNow(int descriptor)
    {
        return Result(SetDescriptorTimes(descriptor: descriptor, times: IntPtr.Zero));
    }

    // utimensat(directory, path, NULL, flags): both times now
    public static int SetTimesNowAt(int directory, ReadOnlySpan<byte> path, int flags)
    {
        return Result(SetTimesBytes(directory: directory, path: Terminated(path), times: IntPtr.Zero, flags: flags));
    }

    // futimens(fd, times) (an empty path) or utimensat(directory, path, times, flags) with the access and modification
    // times given
    public static int SetTimesAt(int directory, ReadOnlySpan<byte> path, ShellFileStatus times, int flags)
    {
        long[] values = [times.AccessSeconds, times.AccessNanoseconds, times.ModifySeconds, times.ModifyNanoseconds];

        return path.IsEmpty
            ? Result(SetDescriptorTimesTo(descriptor: directory, times: values))
            : Result(SetTimesTo(directory: directory, path: Terminated(path), times: values, flags: flags));
    }

    // fcntl(fd, F_GETFL) and fcntl(fd, F_SETFL, flags)
    public static int DescriptorFlags(int descriptor)
    {
        return Control(descriptor: descriptor, command: GET_FLAGS, argument: 0);
    }

    public static int SetDescriptorFlags(int descriptor, int flags)
    {
        return Result(Control(descriptor: descriptor, command: SET_FLAGS, argument: flags));
    }

    // write(2) of all of content, through partial writes and EINTR: 0, or the errno that stopped it
    public static int WriteAll(int descriptor, ReadOnlySpan<byte> content)
    {
        int written = 0;

        while (written < content.Length)
        {
            nint count = Write(descriptor: descriptor, buffer: content[written..], length: content.Length - written);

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

    // read(2) through EINTR: the count, or -1 and the errno
    public static int ReadSome(int descriptor, Span<byte> buffer, out int error)
    {
        while (true)
        {
            nint count = Read(descriptor: descriptor, buffer: buffer, length: buffer.Length);

            if (count >= 0)
            {
                error = 0;

                return (int)count;
            }

            error = Marshal.GetLastPInvokeError();

            if (error != INTERRUPTED)
            {
                return -1;
            }
        }
    }

    // close(2): 0 or the errno
    public static int CloseDescriptor(int descriptor)
    {
        return Result(Close(descriptor));
    }

    // umask(2), which can only be read by setting it: the mask, put back as it was
    public static uint ReadUmask()
    {
        uint mask = Umask(0);
        _ = Umask(mask);

        return mask;
    }

    // umask(2) of the permission bits of mask
    public static void SetUmask(uint mask)
    {
        _ = Umask(mask & NEW_DIRECTORY_MODE);
    }

    public static int SetDescriptorMode(int descriptor, uint mode)
    {
        return Result(ChangeDescriptorMode(descriptor: descriptor, mode: mode));
    }

    public static int SetDescriptorOwner(int descriptor, uint owner, uint group)
    {
        return Result(ChangeDescriptorOwner(descriptor: descriptor, owner: owner, group: group));
    }

    // readlinkat(2): the link's target, or null and the errno
    public static byte[]? ReadLinkAt(int directory, ReadOnlySpan<byte> path, out int error)
    {
        byte[] terminated = Terminated(path);
        int size = READ_LINK_START;

        while (true)
        {
            byte[] buffer = new byte[size];
            nint count = ReadLinkBytes(directory: directory, path: terminated, buffer: buffer, size: size);

            if (count < 0)
            {
                error = Marshal.GetLastPInvokeError();

                return null;
            }

            if (count < size)
            {
                error = 0;

                return buffer[..(int)count];
            }

            size *= 2;
        }
    }

    // symlinkat(2)
    public static int MakeSymbolicLinkAt(ReadOnlySpan<byte> target, int directory, ReadOnlySpan<byte> path)
    {
        return Result(SymbolicLinkAtBytes(target: Terminated(target), directory: directory, path: Terminated(path)));
    }

    // fchmodat(2) with the mode and flags given (no flags: a link at the path is followed)
    public static int ChangeModeAt(int directory, ReadOnlySpan<byte> path, uint mode, int flags)
    {
        return Result(ChangeModeAtBytes(directory: directory, path: Terminated(path), mode: mode, flags: flags));
    }

    // rmdir(2)
    public static int RemoveDirectoryAt(ReadOnlySpan<byte> path)
    {
        return Result(RemoveDirectoryBytes(Terminated(path)));
    }

    // getcwd(3): the working directory's absolute name, or null when it cannot be worked out (it was removed)
    public static byte[]? WorkingDirectoryName()
    {
        int size = WORKING_DIRECTORY_START;

        while (true)
        {
            byte[] buffer = new byte[size];

            if (GetWorkingDirectory(buffer: buffer, size: size) != IntPtr.Zero)
            {
                return buffer[..Array.IndexOf(array: buffer, value: (byte)0)];
            }

            if (Marshal.GetLastPInvokeError() != RANGE)
            {
                return null;
            }

            size *= 2;
        }
    }

    // chdir(2) and fchdir(2)
    public static int ChangeDirectory(ReadOnlySpan<byte> path)
    {
        return Result(ChangeDirectoryBytes(Terminated(path)));
    }

    public static int ChangeDirectoryTo(int descriptor)
    {
        return Result(ChangeDirectoryDescriptor(descriptor));
    }

    // Whether the directory open at descriptor, which this takes over and closes, holds a name other than . and ..,
    // as fdopendir(3) and readdir(3) read it: error is the errno fdopendir or a readdir failed with, 0 when neither did
    public static bool HasEntries(int descriptor, out int error)
    {
        IntPtr stream = OpenDirectoryDescriptor(descriptor);

        if (stream == IntPtr.Zero)
        {
            error = Marshal.GetLastPInvokeError();
            _ = Close(descriptor);

            return false;
        }

        try
        {
            bool found = false;

            for (IntPtr entry = ReadDirectory(stream); entry != IntPtr.Zero; entry = ReadDirectory(stream))
            {
                byte[] name = CopyTerminated(entry + DIRECTORY_ENTRY_NAME_OFFSET);
                found = found || !(name.AsSpan().SequenceEqual("."u8) || name.AsSpan().SequenceEqual(".."u8));
            }

            error = Marshal.GetLastPInvokeError();

            return found;
        }
        finally
        {
            _ = CloseDirectory(stream);
        }
    }

    // realpath(3): the canonical absolute name, or null when it cannot be worked out
    public static byte[]? CanonicalName(ReadOnlySpan<byte> path)
    {
        IntPtr resolved = RealPath(path: Terminated(path), resolved: IntPtr.Zero);

        if (resolved == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return CopyTerminated(resolved);
        }
        finally
        {
            Free(resolved);
        }
    }

    // The names in a directory as readdir(3) gives them, in its order ("." and ".." included); null when opendir
    // fails
    public static IReadOnlyList<byte[]>? DirectoryNames(ReadOnlySpan<byte> path)
    {
        IntPtr stream = OpenDirectory(Terminated(path));

        if (stream == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            List<byte[]> names = [];

            for (IntPtr entry = ReadDirectory(stream); entry != IntPtr.Zero; entry = ReadDirectory(stream))
            {
                names.Add(CopyTerminated(entry + DIRECTORY_ENTRY_NAME_OFFSET));
            }

            return names;
        }
        finally
        {
            _ = CloseDirectory(stream);
        }
    }

    private static byte[] CopyTerminated(IntPtr text)
    {
        List<byte> bytes = [];

        for (int offset = 0; Marshal.ReadByte(ptr: text, ofs: offset) is var value && value != 0; offset++)
        {
            bytes.Add(value);
        }

        return [.. bytes];
    }

    // statvfs(2), which follows links, as df's get_fs_usage (gnulib fsusage.c) asks it about the file system holding a
    // path: the block size df counts in (f_frsize, or f_bsize when that is 0) and the blocks free to a user who is not
    // root (f_bavail); false when the call fails, or in a 32-bit process, whose struct is laid out differently
    public static bool FileSystemSpace(ReadOnlySpan<byte> path, out ulong blockSize, out ulong available)
    {
        Span<byte> buffer = stackalloc byte[FILE_SYSTEM_BUFFER_SIZE];

        if (!Environment.Is64BitProcess || StatVfsBytes(path: Terminated(path), buffer: buffer) != 0)
        {
            blockSize = 0;
            available = 0;

            return false;
        }

        ulong fragmentSize = MemoryMarshal.Read<ulong>(buffer[FRAGMENT_SIZE_OFFSET..]);
        blockSize = fragmentSize != 0 ? fragmentSize : MemoryMarshal.Read<ulong>(buffer);
        available = MemoryMarshal.Read<ulong>(buffer[AVAILABLE_OFFSET..]);

        return true;
    }

    private static byte[] Terminated(ReadOnlySpan<byte> path)
    {
        byte[] terminated = new byte[path.Length + 1];
        path.CopyTo(terminated);

        return terminated;
    }

    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int StatxBytes(int directory, byte[] path, int flags, uint mask, Span<byte> buffer);

    [LibraryImport("libc", EntryPoint = "statvfs", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int StatVfsBytes(byte[] path, Span<byte> buffer);

    [LibraryImport("libc", EntryPoint = "openat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int OpenAtBytes(int directory, byte[] path, int flags, int mode);

    [LibraryImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int MakeDirectoryAtBytes(int directory, byte[] path, uint mode);

    [LibraryImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int UnlinkAtBytes(int directory, byte[] path, int flags);

    [LibraryImport("libc", EntryPoint = "renameat2", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int RenameAtBytes(int fromDirectory, byte[] from, int toDirectory, byte[] to, uint flags);

    [LibraryImport("libc", EntryPoint = "faccessat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int AccessAtBytes(int directory, byte[] path, int access, int flags);

    [LibraryImport("libc", EntryPoint = "futimens", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetDescriptorTimes(int descriptor, IntPtr times);

    [LibraryImport("libc", EntryPoint = "utimensat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetTimesBytes(int directory, byte[] path, IntPtr times, int flags);

    [LibraryImport("libc", EntryPoint = "futimens", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetDescriptorTimesTo(int descriptor, long[] times);

    [LibraryImport("libc", EntryPoint = "utimensat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetTimesTo(int directory, byte[] path, long[] times, int flags);

    [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Control(int descriptor, int command, int argument);

    [LibraryImport("libc", EntryPoint = "umask", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial uint Umask(uint mask);

    [LibraryImport("libc", EntryPoint = "fchmod", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ChangeDescriptorMode(int descriptor, uint mode);

    [LibraryImport("libc", EntryPoint = "fchown", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ChangeDescriptorOwner(int descriptor, uint owner, uint group);

    [LibraryImport("libc", EntryPoint = "readlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint ReadLinkBytes(int directory, byte[] path, byte[] buffer, nint size);

    [LibraryImport("libc", EntryPoint = "symlinkat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SymbolicLinkAtBytes(byte[] target, int directory, byte[] path);

    [LibraryImport("libc", EntryPoint = "fchmodat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ChangeModeAtBytes(int directory, byte[] path, uint mode, int flags);

    [LibraryImport("libc", EntryPoint = "rmdir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int RemoveDirectoryBytes(byte[] path);

    [LibraryImport("libc", EntryPoint = "getcwd", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial IntPtr GetWorkingDirectory(byte[] buffer, nint size);

    [LibraryImport("libc", EntryPoint = "chdir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ChangeDirectoryBytes(byte[] path);

    [LibraryImport("libc", EntryPoint = "fchdir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int ChangeDirectoryDescriptor(int descriptor);

    [LibraryImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial IntPtr OpenDirectoryDescriptor(int descriptor);

    [LibraryImport("libc", EntryPoint = "realpath", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial IntPtr RealPath(byte[] path, IntPtr resolved);

    [LibraryImport("libc", EntryPoint = "free", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial void Free(IntPtr pointer);

    [LibraryImport("libc", EntryPoint = "opendir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial IntPtr OpenDirectory(byte[] path);

    [LibraryImport("libc", EntryPoint = "readdir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial IntPtr ReadDirectory(IntPtr stream);

    [LibraryImport("libc", EntryPoint = "closedir", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int CloseDirectory(IntPtr stream);

    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Statx(int directory, string path, int flags, uint mask, Span<byte> buffer);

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

    // SetLastError only so the generator writes a stub here rather than a bare DllImport (CA1060); getuid never fails
    [LibraryImport("libc", EntryPoint = "getuid", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial uint RealUserId();

    // SetLastError only so the generator writes a stub here rather than a bare DllImport (CA1060); geteuid never fails
    [LibraryImport("libc", EntryPoint = "geteuid", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial uint EffectiveUserId();

    [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Close(int descriptor);
}
