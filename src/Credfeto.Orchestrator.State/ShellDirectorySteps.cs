using System;
using System.Collections.Generic;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State;

// The commands and tests the per-item state directories take besides mkdir -p and touch (ShellSteps), each as the
// same system calls on the same paths in the same order as GNU coreutils 9.12, findutils 4.11 and bash 5.3 make them
// (probed with an LD_PRELOAD call logger): chmod with an octal mode, rmdir, ln -s, find <dir> -mindepth 1 -print
// -quit, and bash's [ -L ], [ -d ] and [ -e ]. The paths are bytes, as the kernel takes them, and a relative one
// starts at the working directory. None of them is given an operand the command would read as an option.
[SupportedOSPlatform("linux")]
public static class ShellDirectorySteps
{
    private const int NOT_FOUND = 2;
    private const int EXISTS = 17;
    private const int NOT_A_DIRECTORY = 20;

    // S_ISUID | S_ISGID, which chmod keeps on a directory when the octal mode has fewer than five digits
    private const uint SET_IDS = 0xC00;

    private const int READ_ONLY = 0x0;
    private const int NO_CONTROLLING_TERMINAL = 0x100;
    private const int NON_BLOCKING = 0x800;
    private const int DIRECTORY_ONLY = 0x10000;
    private const int NO_FOLLOW = 0x20000;
    private const int CLOSE_ON_EXEC = 0x80000;
    private const int PATH_ONLY = 0x200000;

    // chmod <mode> <operand>...: each operand in turn, the failure of one not stopping the next, as fts gives them
    // (FTS_COMFOLLOW | FTS_DEFER_STAT): stat, following a link; a failure with ENOENT where lstat finds something is a
    // dangling link, any other failure is looked at once more (FTS_AGAIN) and then reported; else fchmodat of the
    // mode, keeping a directory's set-user-ID and set-group-ID bits (a mode of fewer than five octal digits), even
    // when the bits would not change. Null when every operand worked, else one line for each that failed.
    public static string? ChangeMode(uint mode, IReadOnlyList<byte[]> operands)
    {
        List<string> failures = [];

        foreach (byte[] operand in operands)
        {
            string? failure = ChangeModeOf(mode: mode, path: operand);

            if (failure is not null)
            {
                failures.Add(failure);
            }
        }

        return failures.Count == 0 ? null : string.Join(separator: '\n', values: failures);
    }

    private static string? ChangeModeOf(uint mode, ReadOnlySpan<byte> path)
    {
        ShellFileStatus? status = Look(path: path, dangling: out bool dangling, error: out int error);

        if (status is null && !dangling)
        {
            // fts_read's FTS_AGAIN: a root it could not stat is looked at once more before it is reported
            status = Look(path: path, dangling: out dangling, error: out error);
        }

        if (status is not { } existing)
        {
            return dangling
                ? $"chmod: cannot operate on dangling symlink {ShellSteps.Show(path)}"
                : $"chmod: cannot access {ShellSteps.Show(path)}: {UnixFiles.Describe(error)}";
        }

        uint wanted = mode | (existing.IsDirectory ? existing.Permissions & SET_IDS : 0);
        int changed = UnixFiles.ChangeModeAt(directory: UnixFiles.WorkingDirectory, path: path, mode: wanted, flags: 0);

        return changed == 0
            ? null
            : $"chmod: changing permissions of {ShellSteps.Show(path)}: {UnixFiles.Describe(changed)}";
    }

    // fts_stat of a root with FTS_COMFOLLOW: what stat finds, or null and the errno, with dangling set when that was
    // ENOENT and lstat finds something (a link to nothing, which fts reports at once)
    private static ShellFileStatus? Look(ReadOnlySpan<byte> path, out bool dangling, out int error)
    {
        ShellFileStatus? found = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            follow: true,
            error: out error
        );
        dangling =
            found is null
            && error == NOT_FOUND
            && UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path, follow: false, error: out _)
                is not null;

        return found;
    }

    // rmdir path
    public static string? RemoveDirectory(ReadOnlySpan<byte> path)
    {
        int error = UnixFiles.RemoveDirectoryAt(path);

        return error == 0 ? null : $"rmdir: failed to remove {ShellSteps.Show(path)}: {UnixFiles.Describe(error)}";
    }

    // ln -s target path: symlinkat of the target at the path, and when that fails with EEXIST or ENOTDIR and the path
    // opens as a directory (O_PATH | O_DIRECTORY, following links), the link is made inside it, named as the target's
    // last part, and that decides. Otherwise the first failure stands.
    public static string? SymbolicLink(ReadOnlySpan<byte> target, ReadOnlySpan<byte> path)
    {
        int error = UnixFiles.MakeSymbolicLinkAt(target: target, directory: UnixFiles.WorkingDirectory, path: path);

        if (error == 0)
        {
            return null;
        }

        if (error is EXISTS or NOT_A_DIRECTORY)
        {
            int directory = UnixFiles.OpenAt(
                directory: UnixFiles.WorkingDirectory,
                path: path,
                flags: PATH_ONLY | DIRECTORY_ONLY | CLOSE_ON_EXEC,
                mode: 0,
                error: out _
            );

            if (directory >= 0)
            {
                try
                {
                    ReadOnlySpan<byte> name = ShellSteps.LastComponent(target);
                    int inside = UnixFiles.MakeSymbolicLinkAt(target: target, directory: directory, path: name);

                    return inside == 0
                        ? null
                        : $"ln: failed to create symbolic link {ShellSteps.Show(path)}/{ShellSteps.Show(name)}: "
                            + UnixFiles.Describe(inside);
                }
                finally
                {
                    ShellSteps.Release(directory);
                }
            }
        }

        return $"ln: failed to create symbolic link {ShellSteps.Show(path)}: {UnixFiles.Describe(error)}";
    }

    // Whether find path -mindepth 1 -print -quit prints anything or fails. find keeps the working directory (an open
    // of "." read-only, else its name from getcwd, without which it stops), lstats the path and, for a directory,
    // opens it with O_NOFOLLOW and reads its names, printing the first that is not "." or "..". Anything else at depth
    // 0 prints nothing. A path it cannot look at, a directory it cannot open or read, or a failure to go back to the
    // working directory (fchdir, or chdir to the name) makes it fail.
    public static bool FindsAnything(ReadOnlySpan<byte> path)
    {
        int saved = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: "."u8,
            flags: READ_ONLY | CLOSE_ON_EXEC,
            mode: 0,
            error: out _
        );
        byte[]? savedName = null;

        if (saved < 0)
        {
            savedName = UnixFiles.WorkingDirectoryName();

            if (savedName is null)
            {
                return true;
            }
        }

        try
        {
            bool found = Lists(path);
            int restored = savedName is null
                ? UnixFiles.ChangeDirectoryTo(saved)
                : UnixFiles.ChangeDirectory(savedName);

            return found || restored != 0;
        }
        finally
        {
            ShellSteps.Release(saved);
        }
    }

    private static bool Lists(ReadOnlySpan<byte> path)
    {
        ShellFileStatus? status = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            follow: false,
            error: out _
        );

        if (status is not { } existing)
        {
            return true;
        }

        if (!existing.IsDirectory)
        {
            return false;
        }

        int directory = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: READ_ONLY | DIRECTORY_ONLY | NO_FOLLOW | NON_BLOCKING | NO_CONTROLLING_TERMINAL | CLOSE_ON_EXEC,
            mode: 0,
            error: out _
        );

        if (directory < 0)
        {
            return true;
        }

        bool found = UnixFiles.HasEntries(descriptor: directory, error: out int error);

        return found || error != 0;
    }

    // bash's [ -L path ]: lstat finds a symbolic link (an empty path is no, without a look)
    public static bool IsSymbolicLink(ReadOnlySpan<byte> path)
    {
        return !path.IsEmpty
            && UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path, follow: false, error: out _)
                is { IsSymbolicLink: true };
    }

    // bash's [ -d path ]: stat, following links, finds a directory
    public static bool IsDirectory(ReadOnlySpan<byte> path)
    {
        return !path.IsEmpty
            && UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path, follow: true, error: out _)
                is { IsDirectory: true };
    }

    // bash's [ -e path ]: stat, following links, finds anything
    public static bool Exists(ReadOnlySpan<byte> path)
    {
        return !path.IsEmpty
            && UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path, follow: true, error: out _)
                is not null;
    }
}
