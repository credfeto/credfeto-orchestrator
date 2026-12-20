using System;
using System.Runtime.Versioning;
using System.Text;

namespace Credfeto.Orchestrator.State;

// The shell commands the lib/state writes run, each as the same system calls on the same paths in the same order as
// GNU coreutils 9.12 and bash 5.3 make them (probed with an LD_PRELOAD call logger): mkdir -p, bash's > and >>
// redirections and the write after them, touch, rm -f, and mv with no options (or -f, which makes the same calls) and
// stdin not a terminal. Each gives back null when the
// command succeeds, else a line saying what failed and why; the paths are bytes, as the kernel takes them, and a
// relative one starts at the working directory.
[SupportedOSPlatform("linux")]
public static class ShellSteps
{
    private const int NOT_FOUND = 2;
    private const int NO_DEVICE = 6;
    private const int WOULD_BLOCK = 11;
    private const int PERMISSION_DENIED = 13;
    private const int EXISTS = 17;
    private const int CROSS_DEVICE = 18;
    private const int NOT_A_DIRECTORY = 20;
    private const int READ_ONLY_FILE_SYSTEM = 30;

    private const int WRITE_ONLY = 0x1;
    private const int CREATE = 0x40;
    private const int EXCLUSIVE = 0x80;
    private const int NO_CONTROLLING_TERMINAL = 0x100;
    private const int TRUNCATE = 0x200;
    private const int APPEND = 0x400;
    private const int NON_BLOCKING = 0x800;
    private const int DIRECTORY_ONLY = 0x10000;
    private const int NO_FOLLOW = 0x20000;
    private const int CLOSE_ON_EXEC = 0x80000;
    private const int PATH_ONLY = 0x200000;

    // renameat2's RENAME_NOREPLACE
    private const uint NO_REPLACE = 1;

    private const int SEARCH = 1;

    // 0666 and 0777, which the umask takes away from
    private const int NEW_FILE_MODE = 0x1B6;
    private const uint NEW_DIRECTORY_MODE = 0x1FF;

    // S_IWUSR | S_IXUSR, which mkdir -p keeps for the parents it makes whatever the umask
    private const uint OWNER_WRITE_SEARCH = 0xC0;

    // S_IRWXU: what mv's cross-device copy opens the new file with before it sets the mode
    private const uint OWNER_ALL = 0x1C0;

    private const byte SLASH = (byte)'/';
    private const byte DASH = (byte)'-';

    private const int COPY_CHUNK = 65536;

    // The long options of mkdir that end it with success without doing anything: --help and --version, as any
    // abbreviation getopt takes for one of them alone
    private static readonly string[] HelpOrVersion =
    [
        "--h",
        "--he",
        "--hel",
        "--help",
        "--vers",
        "--versi",
        "--versio",
        "--version",
    ];

    // mkdir -p <directory>: coreutils' make_dir_parents with gnulib's mkancesdirs. Each parent is made with mode 0777
    // under the umask less u+wx, then entered as savewd_chdir enters it (opened with O_NOFOLLOW when it was just made,
    // else as chdir follows it, each needing search permission); a parent that is there already is fine whatever made
    // the mkdir fail. The last part is made with 0777 under the umask, and is fine when mkdir failed other than with
    // ENOENT and stat says a directory is there.
    public static string? MakeDirectoryParents(ReadOnlySpan<byte> directory)
    {
        if (IsOption(directory))
        {
            return IsHelpOrVersion(directory)
                ? null
                : $"mkdir -p {Show(directory)}: mkdir takes it as an option, and makes nothing";
        }

        return MakeDirectoryParentsFailure(directory) is { } failure
            ? $"mkdir -p {Show(directory)}: {failure.Describe()}"
            : null;
    }

    // mkdir -p <directory> as MakeDirectoryParents makes it, for a directory that does not start with a dash: null when
    // it succeeded, else the failure mkdir reports, naming the path its message names (the parent made or entered so
    // far for a parent, the whole directory for the last part)
    public static MakeDirectoryFailure? MakeDirectoryParentsFailure(ReadOnlySpan<byte> directory)
    {
        uint umask = UnixFiles.ReadUmask();
        int current = UnixFiles.WorkingDirectory;

        try
        {
            int prefix = MakeParents(
                directory: directory,
                umask: umask,
                current: ref current,
                failure: out MakeDirectoryFailure? failure
            );

            return failure ?? MakeLast(directory: directory, last: directory[prefix..], current: current);
        }
        finally
        {
            Release(current);
        }
    }

    // mkancesdirs: makes and enters each parent, giving back where the last part starts
    private static int MakeParents(
        ReadOnlySpan<byte> directory,
        uint umask,
        ref int current,
        out MakeDirectoryFailure? failure
    )
    {
        int separator = -1;
        int component = 0;
        int position = 0;
        failure = null;

        while (true)
        {
            byte character = At(text: directory, index: position);
            position++;

            if (character == 0)
            {
                return component;
            }

            byte next = At(text: directory, index: position);

            if (next == SLASH)
            {
                if (character != SLASH)
                {
                    separator = position;
                }
            }
            else if (character == SLASH && next != 0 && separator >= 0)
            {
                ReadOnlySpan<byte> name = directory[component..separator];

                if (!name.SequenceEqual("."u8))
                {
                    failure = EnterParent(
                        directory: directory[..separator],
                        name: name,
                        umask: umask,
                        current: ref current
                    );

                    if (failure is not null)
                    {
                        return -1;
                    }
                }

                component = position;
            }
        }
    }

    // directory is the path up to the end of this parent, which mkdir's message names
    private static MakeDirectoryFailure? EnterParent(
        ReadOnlySpan<byte> directory,
        ReadOnlySpan<byte> name,
        uint umask,
        ref int current
    )
    {
        int made = 0;
        bool justMade = false;

        if (!name.SequenceEqual(".."u8))
        {
            made = MakeParent(current: current, name: name, umask: umask);
            justMade = made == 0;
        }

        int error = Enter(current: ref current, name: name, justMade: justMade);

        if (error == 0)
        {
            return null;
        }

        if (made != 0 && error == NOT_FOUND)
        {
            error = made;
        }

        return new(Path: directory.ToArray(), Shown: name.ToArray(), Error: error, Stat: false);
    }

    // make_ancestor: mkdir (name, 0777) with u+wx taken out of the umask while it runs
    private static int MakeParent(int current, ReadOnlySpan<byte> name, uint umask)
    {
        bool selfDenying = (umask & OWNER_WRITE_SEARCH) != 0;

        if (selfDenying)
        {
            UnixFiles.SetUmask(umask & ~OWNER_WRITE_SEARCH);
        }

        int error = UnixFiles.MakeDirectoryAt(directory: current, path: name, mode: NEW_DIRECTORY_MODE);

        if (selfDenying)
        {
            UnixFiles.SetUmask(umask);
        }

        return error;
    }

    // savewd_chdir: a directory just made is opened without following a link (an open refused for want of read
    // permission falls back to chdir); chdir and fchdir both need search permission on the directory
    private static int Enter(ref int current, ReadOnlySpan<byte> name, bool justMade)
    {
        int descriptor = -1;
        int error;

        if (justMade)
        {
            descriptor = UnixFiles.OpenAt(
                directory: current,
                path: name,
                flags: DIRECTORY_ONLY | NO_CONTROLLING_TERMINAL | NON_BLOCKING | NO_FOLLOW | CLOSE_ON_EXEC,
                mode: 0,
                error: out error
            );

            if (descriptor < 0 && error != PERMISSION_DENIED)
            {
                return error;
            }
        }

        if (descriptor < 0)
        {
            descriptor = UnixFiles.OpenAt(
                directory: current,
                path: name,
                flags: PATH_ONLY | DIRECTORY_ONLY | CLOSE_ON_EXEC,
                mode: 0,
                error: out error
            );

            if (descriptor < 0)
            {
                return error;
            }
        }

        error = UnixFiles.AccessAt(
            directory: descriptor,
            path: [],
            access: SEARCH,
            flags: UnixFiles.EmptyPath | UnixFiles.EffectiveAccess
        );

        if (error != 0)
        {
            Release(descriptor);

            return error;
        }

        Release(current);
        current = descriptor;

        return 0;
    }

    private static MakeDirectoryFailure? MakeLast(ReadOnlySpan<byte> directory, ReadOnlySpan<byte> last, int current)
    {
        int error = UnixFiles.MakeDirectoryAt(directory: current, path: last, mode: NEW_DIRECTORY_MODE);

        if (error == 0)
        {
            return null;
        }

        if (error != NOT_FOUND)
        {
            ShellFileStatus? status = UnixFiles.StatusAt(
                directory: current,
                path: last,
                follow: true,
                error: out int statusError
            );

            if (status is { IsDirectory: true })
            {
                return null;
            }

            if (status is null && error == EXISTS && statusError != NOT_FOUND && statusError != NOT_A_DIRECTORY)
            {
                return new(Path: directory.ToArray(), Shown: directory.ToArray(), Error: statusError, Stat: true);
            }
        }

        return new(Path: directory.ToArray(), Shown: directory.ToArray(), Error: error, Stat: false);
    }

    // > path, then one write of content: bash opens the file with O_WRONLY | O_CREAT | O_TRUNC and mode 0666 (links
    // followed, a dangling one making its target, a file written in place whoever else links it). The tool opens it
    // O_NONBLOCK as well, so a FIFO with no reader, where bash would wait for ever, is refused untouched instead, and
    // with a reader the flag is cleared and the write is the one bash makes.
    public static string? Redirect(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content)
    {
        return Write(path: path, content: content, mode: TRUNCATE, redirection: ">");
    }

    // >> path, then the write of content: bash opens the file with O_WRONLY | O_CREAT | O_APPEND and mode 0666 (links
    // followed, as for >), so each write lands at the end of the file, and writes until all of it is there or a write
    // fails; a FIFO with no reader is refused as for >
    public static string? Append(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content)
    {
        return Write(path: path, content: content, mode: APPEND, redirection: ">>");
    }

    private static string? Write(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content, int mode, string redirection)
    {
        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: WRITE_ONLY | CREATE | mode | NON_BLOCKING | CLOSE_ON_EXEC,
            mode: NEW_FILE_MODE,
            error: out int error
        );

        if (descriptor < 0 && error == WOULD_BLOCK)
        {
            // A lease on a regular file, which bash's blocking open waits out
            descriptor = UnixFiles.OpenAt(
                directory: UnixFiles.WorkingDirectory,
                path: path,
                flags: WRITE_ONLY | CREATE | mode | CLOSE_ON_EXEC,
                mode: NEW_FILE_MODE,
                error: out error
            );
        }

        if (descriptor < 0)
        {
            if (error == NO_DEVICE && IsFifo(path))
            {
                throw new StateRefusedException(
                    $"{Show(path)} is a FIFO with no reader, which bash's {redirection} would wait on for ever"
                );
            }

            return $"{redirection} {Show(path)}: {UnixFiles.Describe(error)}";
        }

        try
        {
            int flags = UnixFiles.DescriptorFlags(descriptor);
            error = flags < 0 ? 0 : UnixFiles.SetDescriptorFlags(descriptor: descriptor, flags: flags & ~NON_BLOCKING);
            error = error != 0 ? error : UnixFiles.WriteAll(descriptor: descriptor, content: content);

            return error == 0 ? null : $"write to {Show(path)}: {UnixFiles.Describe(error)}";
        }
        finally
        {
            // bash takes no notice of the close
            _ = UnixFiles.CloseDescriptor(descriptor);
        }
    }

    private static bool IsFifo(ReadOnlySpan<byte> path)
    {
        return UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path, follow: true, error: out _)
            is { IsFifo: true };
    }

    // touch path: open (path, O_WRONLY | O_CREAT | O_NONBLOCK | O_NOCTTY, 0666), then futimens (fd, NULL) when it
    // opened, else utimensat (AT_FDCWD, path, NULL, 0), which follows a link; it succeeds when the times were set, so a
    // directory, a FIFO or a read-only file of one's own has its times set too
    public static string? Touch(ReadOnlySpan<byte> path)
    {
        if (IsOption(path))
        {
            return $"touch {Show(path)}: touch takes it as an option, and touches nothing";
        }

        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: WRITE_ONLY | CREATE | NON_BLOCKING | NO_CONTROLLING_TERMINAL | CLOSE_ON_EXEC,
            mode: NEW_FILE_MODE,
            error: out int openError
        );

        if (descriptor >= 0)
        {
            int timesError = UnixFiles.SetTimesNow(descriptor);
            int closeError = UnixFiles.CloseDescriptor(descriptor);

            if (closeError != 0)
            {
                return $"touch: failed to close {Show(path)}: {UnixFiles.Describe(closeError)}";
            }

            return timesError == 0 ? null : $"touch: setting times of {Show(path)}: {UnixFiles.Describe(timesError)}";
        }

        int error = UnixFiles.SetTimesNowAt(directory: UnixFiles.WorkingDirectory, path: path, flags: 0);

        return error == 0 ? null : $"touch: cannot touch {Show(path)}: {UnixFiles.Describe(openError)}";
    }

    // rm -f path: lstat, a directory refused ("Is a directory"), anything else unlinked; nothing there, or a part of
    // the path that is not a directory, is success
    public static string? RemoveForced(ReadOnlySpan<byte> path)
    {
        if (IsOption(path))
        {
            return $"rm -f {Show(path)}: rm takes it as an option, and removes nothing";
        }

        if (
            UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path, follow: false, error: out _) is
            { IsDirectory: true }
        )
        {
            return $"rm: cannot remove {Show(path)}: Is a directory";
        }

        int error = UnixFiles.RemoveAt(directory: UnixFiles.WorkingDirectory, path: path, flags: 0);

        if (error == READ_ONLY_FILE_SYSTEM)
        {
            // Some kernels say EROFS for a missing file: rm looks again, so a missing one is still success
            if (
                UnixFiles.StatusAt(
                    directory: UnixFiles.WorkingDirectory,
                    path: path,
                    follow: false,
                    error: out int statusError
                )
                is null
            )
            {
                error = statusError;
            }
        }

        return error is 0 or NOT_FOUND or NOT_A_DIRECTORY
            ? null
            : $"rm: cannot remove {Show(path)}: {UnixFiles.Describe(error)}";
    }

    // mv source destination: rename without replacing first; failing that, a destination that opens as a directory
    // (following links) takes the source as destination/<source's last part>; else (or when that name is taken too)
    // copy.c's checks on the existing name decide, then a plain rename, and a move across file systems copies and
    // removes
    public static string? Move(ReadOnlySpan<byte> source, ReadOnlySpan<byte> destination)
    {
        if (IsOption(source) || IsOption(destination))
        {
            return $"mv {Show(source)} {Show(destination)}: mv takes them as options, and moves nothing";
        }

        int error = UnixFiles.RenameAt(
            fromDirectory: UnixFiles.WorkingDirectory,
            from: source,
            toDirectory: UnixFiles.WorkingDirectory,
            to: destination,
            flags: NO_REPLACE
        );

        if (error == 0)
        {
            return null;
        }

        int target = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: destination,
            flags: PATH_ONLY | DIRECTORY_ONLY | CLOSE_ON_EXEC,
            mode: 0,
            error: out _
        );

        if (target < 0)
        {
            return ShellMove.Over(
                source: source,
                directory: UnixFiles.WorkingDirectory,
                destination: destination,
                renameError: error
            );
        }

        try
        {
            ReadOnlySpan<byte> name = LastComponent(source);
            error = UnixFiles.RenameAt(
                fromDirectory: UnixFiles.WorkingDirectory,
                from: source,
                toDirectory: target,
                to: name,
                flags: NO_REPLACE
            );

            return error == 0
                ? null
                : ShellMove.Over(source: source, directory: target, destination: name, renameError: error);
        }
        finally
        {
            Release(target);
        }
    }

    // gnulib last_component: the part after the last run of slashes that something follows
    public static ReadOnlySpan<byte> LastComponent(ReadOnlySpan<byte> path)
    {
        int start = 0;

        while (start < path.Length && path[start] == SLASH)
        {
            start++;
        }

        bool lastWasSlash = false;

        for (int index = start; index < path.Length; index++)
        {
            if (path[index] == SLASH)
            {
                lastWasSlash = true;
            }
            else if (lastWasSlash)
            {
                start = index;
                lastWasSlash = false;
            }
        }

        return path[start..];
    }

    // dirname(1) of path: everything before its last component less the slashes in between (but a leading slash
    // kept), or "." when that is nothing
    public static ReadOnlySpan<byte> DirectoryName(ReadOnlySpan<byte> path)
    {
        int prefix = path.Length > 0 && path[0] == SLASH ? 1 : 0;
        int length = path.Length - LastComponent(path).Length;

        while (prefix < length && path[length - 1] == SLASH)
        {
            length--;
        }

        return length == 0 ? "."u8 : path[..length];
    }

    // An argument getopt reads as options: a dash and something after it
    private static bool IsOption(ReadOnlySpan<byte> text)
    {
        return text.Length > 1 && text[0] == DASH;
    }

    // Whether mkdir takes the operand as --help or --version, printing its help or version on stdout
    internal static bool PrintsHelpOrVersion(ReadOnlySpan<byte> directory)
    {
        return IsOption(directory) && IsHelpOrVersion(directory);
    }

    private static bool IsHelpOrVersion(ReadOnlySpan<byte> text)
    {
        foreach (string option in HelpOrVersion)
        {
            if (text.SequenceEqual(Encoding.ASCII.GetBytes(option)))
            {
                return true;
            }
        }

        return false;
    }

    private static byte At(ReadOnlySpan<byte> text, int index)
    {
        return index < text.Length ? text[index] : (byte)0;
    }

    internal static void Release(int descriptor)
    {
        if (descriptor >= 0)
        {
            _ = UnixFiles.CloseDescriptor(descriptor);
        }
    }

    // A path for a message: quoted, with any byte that is not UTF-8 shown as U+FFFD
    public static string Show(ReadOnlySpan<byte> path)
    {
        return "'" + Encoding.UTF8.GetString(path) + "'";
    }

    // Constants ShellMove shares
    internal const int CrossDevice = CROSS_DEVICE;
    internal const int Exists = EXISTS;
    internal const int NotFound = NOT_FOUND;
    internal const int ReadOnlyNoFollow = NO_FOLLOW | CLOSE_ON_EXEC;
    internal const int NewExclusive = WRITE_ONLY | CREATE | EXCLUSIVE | CLOSE_ON_EXEC;
    internal const uint OwnerAll = OWNER_ALL;
    internal const int CopyChunk = COPY_CHUNK;
}
