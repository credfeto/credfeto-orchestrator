using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// Session's files (slice 127 of 128 of #252, in this process since slice 130 of 141): temporary files and directories
// made as mktemp made them (TMPDIR set to the directory given, mode 0600 or 0700), what is at a path judged as test
// judged it, the files under a directory and the per-item directory's idleness as transcript_item_idle's find judged
// them, and plain reads and writes
public sealed partial class SessionTools
{
    private const long NANOSECONDS_PER_TICK = 100;

    public string? TemporaryFile(string directory, string suffix)
    {
        return MakeTemporary(directory: directory, suffix: suffix, directoryWanted: false);
    }

    public string? TemporaryDirectory(string directory, string suffix)
    {
        return MakeTemporary(directory: directory, suffix: suffix, directoryWanted: true);
    }

    public bool WriteFile(string path, ReadOnlySpan<byte> content)
    {
        try
        {
            using FileStream stream = new(path: path, mode: FileMode.Create, access: FileAccess.Write);
            stream.Write(content);

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public byte[]? ReadFile(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public bool CopyFile(string source, string destination)
    {
        return Attempt(() => File.Copy(sourceFileName: source, destFileName: destination, overwrite: true));
    }

    public bool MakeDirectories(string path)
    {
        return Attempt(() => Directory.CreateDirectory(path));
    }

    public bool OwnerOnly(string path)
    {
        return Attempt(() =>
            File.SetUnixFileMode(
                path: path,
                mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            )
        );
    }

    public bool Touch(string path)
    {
        return Attempt(() =>
            Directory.SetLastWriteTimeUtc(path: path, lastWriteTimeUtc: TimeProvider.System.GetUtcNow().UtcDateTime)
        );
    }

    public bool Delete(string path)
    {
        return path.Length == 0 || Attempt(() => File.Delete(path));
    }

    public bool DeleteTree(string path)
    {
        SessionPathKind kind = this.Kind(path: path, follow: false);

        return kind switch
        {
            SessionPathKind.Missing => true,
            SessionPathKind.Directory => Attempt(() => Directory.Delete(path: path, recursive: true)),
            _ => this.Delete(path),
        };
    }

    // test -L (when links are not followed), then -S, -d, -f and -e, each through statx(2)
    public SessionPathKind Kind(string path, bool follow)
    {
        byte[] name = Encoding.UTF8.GetBytes(path);
        bool link = !follow && Status(path: name, follow: false) is { IsSymbolicLink: true };
        ShellFileStatus? target = Status(path: name, follow: true);

        return link ? LinkKind(target) : TargetKind(target);
    }

    private static SessionPathKind LinkKind(ShellFileStatus? target)
    {
        return target is null ? SessionPathKind.DanglingLink : SessionPathKind.Link;
    }

    private static SessionPathKind TargetKind(ShellFileStatus? target)
    {
        return target switch
        {
            null => SessionPathKind.Missing,
            { IsSocket: true } => SessionPathKind.Socket,
            { IsDirectory: true } => SessionPathKind.Directory,
            { IsRegularFile: true } => SessionPathKind.File,
            _ => SessionPathKind.Other,
        };
    }

    public IReadOnlyList<string>? Entries(string directory)
    {
        try
        {
            return
            [
                .. Directory
                    .EnumerateFileSystemEntries(directory)
                    .Where(entry => !Path.GetFileName(entry.AsSpan()).StartsWith('.'))
                    .Order(StringComparer.Ordinal),
            ];
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    // find <directory> -name .git -prune -o -type f -print0: the regular files under the directory (links not followed,
    // anything named .git left out, a directory that cannot be read skipped), relative to it, in ordinal order
    public IReadOnlyList<string> Files(string directory)
    {
        byte[] start = Encoding.UTF8.GetBytes(directory);
        FileWalk walk = new(Recent: null);

        if (Status(path: start, follow: false) is { IsDirectory: true })
        {
            Walk(directory: start, prefix: string.Empty, walk: walk);
        }

        return [.. walk.Files.Order(StringComparer.Ordinal)];
    }

    // transcript_item_idle: true when idle, false when not, null when the directory could not be read. Not idle when a
    // regular file under it (links not followed) was modified within the minutes, or the directory itself was (counted
    // when directoryTimeCounts, or when it holds no file); find's ! -mmin +<minutes> is "no more than that many minutes
    // ago" to the nanosecond
    public bool? Idle(string directory, int minutes, bool directoryTimeCounts)
    {
        byte[] start = Encoding.UTF8.GetBytes(directory);
        DateTimeOffset now = this._time.GetUtcNow();
        TimeSpan window = TimeSpan.FromMinutes(minutes);
        ShellFileStatus? own = Status(path: start, follow: false);

        if (own is not { } itself)
        {
            return null;
        }

        FileWalk walk = new(Recent: status => IsRecent(status: status, now: now, window: window));

        if (itself.IsDirectory)
        {
            Walk(directory: start, prefix: string.Empty, walk: walk);
        }
        else if (itself.IsRegularFile)
        {
            walk.Found(name: directory, status: itself);
        }

        bool directoryRecent =
            (directoryTimeCounts || walk.Files.Count == 0) && IsRecent(status: itself, now: now, window: window);

        return Verdict(recent: directoryRecent || walk.AnyRecent, failed: walk.Failed);
    }

    // Not idle when something was recent, else idle unless the walk could not read everything
    private static bool? Verdict(bool recent, bool failed)
    {
        return (recent, failed) switch
        {
            (true, _) => false,
            (false, true) => null,
            _ => true,
        };
    }

    private static bool IsRecent(ShellFileStatus status, DateTimeOffset now, TimeSpan window)
    {
        DateTimeOffset modified = DateTimeOffset
            .FromUnixTimeSeconds(status.ModifySeconds)
            .AddTicks(status.ModifyNanoseconds / NANOSECONDS_PER_TICK);

        return now - modified <= window;
    }

    // Every regular file under the directory, depth first, stopping once a recent one is found
    private static void Walk(byte[] directory, string prefix, FileWalk walk)
    {
        IReadOnlyList<byte[]>? names = UnixFiles.DirectoryNames(directory);

        if (names is null)
        {
            walk.Failed = true;

            return;
        }

        foreach (byte[] name in names)
        {
            if (walk.AnyRecent)
            {
                return;
            }

            if (IsSkipped(name))
            {
                continue;
            }

            byte[] child = [.. directory, (byte)'/', .. name];
            string relative = prefix + Encoding.UTF8.GetString(name);

            switch (Status(path: child, follow: false))
            {
                case null:
                    walk.Failed = true;

                    break;
                case { IsDirectory: true }:
                    Walk(directory: child, prefix: relative + "/", walk: walk);

                    break;
                case { IsRegularFile: true } file:
                    walk.Found(name: relative, status: file);

                    break;
            }
        }
    }

    // ".", ".." and anything named .git
    private static bool IsSkipped(ReadOnlySpan<byte> name)
    {
        return name.SequenceEqual("."u8) || name.SequenceEqual(".."u8) || name.SequenceEqual(".git"u8);
    }

    private static ShellFileStatus? Status(byte[] path, bool follow)
    {
        return UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path, follow: follow, error: out _);
    }

    // TMPDIR=<directory> mktemp [-d] --suffix=<suffix> (the caller's TMPDIR for none), made in this process: the path,
    // or null when it could not be made
    private static string? MakeTemporary(string directory, string suffix, bool directoryWanted)
    {
        byte[] parent =
            directory.Length == 0
                ? HereString.TemporaryDirectory(ProcessEnvironment.ReadOwn())
                : Encoding.UTF8.GetBytes(directory);
        byte[]? made = LocalSteps.MakeTemporary(directory: parent, suffix: suffix, directoryWanted: directoryWanted);

        return made is null ? null : Encoding.UTF8.GetString(made);
    }

    private static bool Attempt(Action action)
    {
        try
        {
            action();

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
