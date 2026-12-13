using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.State.Tests;

// The state directory of a test/fixtures/state-writes-parity.json case, built and listed as
// test/oneshot-state-writes-parity.bats builds and lists it; names are raw bytes throughout, so a name that is not
// UTF-8 is made, listed and removed as it is
[SupportedOSPlatform("linux")]
internal static class StateWritesTree
{
    private const uint OWNER_ALL = 0x1C0;
    private const uint NEW_DIRECTORY_MODE = 0x1FF;
    private const int NEW_FILE_MODE = 0x1B6;
    private const int ALREADY_EXISTS = 17;
    private const int REMOVE_DIRECTORY = 0x200;

    // Write only, created, truncated; read only, not blocking (a FIFO is never read)
    private const int WRITE_FLAGS = 0x1 | 0x40 | 0x200 | 0x80000;
    private const int READ_FLAGS = 0x0 | 0x800 | 0x80000;
    private const int READ_CHUNK = 65536;

    // The times a file marked old starts with, as test/oneshot-state-writes-parity.bats sets them (2001-01-01)
    private const long OLD_SECONDS = 978307200;

    public static string Decoded(string text)
    {
        // An argument or name that is not UTF-8 reaches .NET with the bad bytes replaced, as on the command line
        return Encoding.UTF8.GetString(PrintfEscapes.Decode(text));
    }

    // The files, then their modes, last file first, so a directory's own mode comes after the files made in it
    public static Task CreateAsync(string state, StateWritesParityCase parity, CancellationToken cancellationToken)
    {
        byte[] root = Encoding.UTF8.GetBytes(state);
        MakeDirectories(parity.SessionDirectory ? [.. root, .. "/owner/repo"u8] : root);
        List<(byte[] Path, string Mode)> modes = [];

        foreach (StateWritesParityFile file in parity.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] path = Under(root: root, relative: file.Path);
            MakeDirectories(path.AsSpan(start: 0, length: path.AsSpan().LastIndexOf((byte)'/')).ToArray());
            Create(root: root, path: path, file: file);
            modes.Insert(index: 0, item: (path, file.Mode));
        }

        foreach ((byte[] path, string mode) in modes.Where(entry => entry.Mode.Length > 0))
        {
            NativeMethods.ChangeModeIfAllowed(path: path, mode: (int)StateWritesParityFixture.ParseMode(mode));
        }

        // A directory's times last, as making anything in it sets them
        foreach (StateWritesParityFile file in parity.Files.Where(file => file.Directory && file.Old))
        {
            MakeOld(Under(root: root, relative: file.Path));
        }

        return Task.CompletedTask;
    }

    private static byte[] Under(byte[] root, string relative)
    {
        return [.. root, (byte)'/', .. PrintfEscapes.Decode(relative)];
    }

    private static void Create(byte[] root, byte[] path, StateWritesParityFile file)
    {
        if (file.Directory)
        {
            MakeDirectories(path);
        }
        else if (file.Link is not null)
        {
            Check(
                result: UnixFiles.MakeSymbolicLinkAt(
                    target: PrintfEscapes.Decode(file.Link),
                    directory: UnixFiles.WorkingDirectory,
                    path: path
                ),
                what: "symlink",
                path: path
            );
        }
        else if (file.HardLink is not null)
        {
            NativeMethods.HardLink(existing: Under(root: root, relative: file.HardLink), path: path);
        }
        else if (file.Fifo)
        {
            NativeMethods.Fifo(path);
        }
        else
        {
            WriteFile(path: path, content: PrintfEscapes.Decode(file.Content));

            if (file.Old)
            {
                MakeOld(path);
            }
        }
    }

    // mkdir -p under the build umask: each missing component made, an existing one left as it is
    private static void MakeDirectories(byte[] path)
    {
        for (int end = 1; end <= path.Length; end++)
        {
            if (end < path.Length && path[end] != (byte)'/')
            {
                continue;
            }

            int result = UnixFiles.MakeDirectoryAt(
                directory: UnixFiles.WorkingDirectory,
                path: path.AsSpan(start: 0, length: end),
                mode: NEW_DIRECTORY_MODE
            );

            if (result is not 0 and not ALREADY_EXISTS)
            {
                throw new IOException("mkdir " + Show(path) + " failed: " + UnixFiles.Describe(result));
            }
        }
    }

    private static void WriteFile(byte[] path, byte[] content)
    {
        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: WRITE_FLAGS,
            mode: NEW_FILE_MODE,
            out int error
        );
        Check(result: descriptor < 0 ? error : 0, what: "open", path: path);

        try
        {
            Check(result: UnixFiles.WriteAll(descriptor: descriptor, content: content), what: "write", path: path);
        }
        finally
        {
            _ = UnixFiles.CloseDescriptor(descriptor);
        }
    }

    // touch -d @978307200: the access and modification times, following a link
    private static void MakeOld(byte[] path)
    {
        ShellFileStatus times = new(
            Mode: 0,
            Links: 0,
            Owner: 0,
            Group: 0,
            Inode: 0,
            DeviceMajor: 0,
            DeviceMinor: 0,
            AccessSeconds: OLD_SECONDS,
            AccessNanoseconds: 0,
            ModifySeconds: OLD_SECONDS,
            ModifyNanoseconds: 0
        );
        Check(
            result: UnixFiles.SetTimesAt(directory: UnixFiles.WorkingDirectory, path: path, times: times, flags: 0),
            what: "utimensat",
            path: path
        );
    }

    private static void Check(int result, string what, byte[] path)
    {
        if (result != 0)
        {
            throw new IOException(what + " " + Show(path) + " failed: " + UnixFiles.Describe(result));
        }
    }

    private static string Show(byte[] path)
    {
        return PrintfEscapes.Encode(path);
    }

    // Every path under the state directory, links not followed, sorted bytewise: type, path, mode and the content or
    // link target, each as printf %b text; a directory that cannot be read lists without what is in it, as find gives
    public static async Task<IReadOnlyList<string>> ListAsync(string state, CancellationToken cancellationToken)
    {
        byte[] root = Encoding.UTF8.GetBytes(state);
        List<byte[]> paths = [];
        AddEntries(root: root, relative: "."u8.ToArray(), paths: paths);
        List<string> entries = [];

        foreach (byte[] relative in paths.Order(ByteOrder.Instance))
        {
            cancellationToken.ThrowIfCancellationRequested();
            entries.Add(Entry(path: [.. root, .. relative.AsSpan(1)], relative: relative));
        }

        return await Task.FromResult(entries);
    }

    private static string Entry(byte[] path, byte[] relative)
    {
        ShellFileStatus status = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            follow: false,
            out _
        ) ?? throw new InvalidOperationException(Show(path) + " went away while listing");
        string name = PrintfEscapes.Encode(relative);
        string mode = StateWritesParityFixture.Mode(status.Permissions);
        string old = status.ModifySeconds == OLD_SECONDS ? StateWritesParityFixture.OldSuffix : string.Empty;

        if (status.IsSymbolicLink)
        {
            byte[] target = UnixFiles.ReadLinkAt(directory: UnixFiles.WorkingDirectory, path: path, out _) ?? [];

            return $"l {name}  {PrintfEscapes.Encode(target)}";
        }

        // Anything but a file, a directory or a link (a FIFO) lists with no mode and no target, as find and readlink
        // give
        if (!status.IsDirectory && !status.IsRegularFile)
        {
            return $"p {name}  ";
        }

        if (status.IsDirectory)
        {
            return $"d {name} {mode} " + old;
        }

        return $"f {name} {mode} {PrintfEscapes.Encode(Read(path))}{old}";
    }

    // A file that cannot be read lists as empty, as bash's redirection from it gives nothing
    private static byte[] Read(byte[] path)
    {
        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: READ_FLAGS,
            mode: 0,
            out _
        );

        if (descriptor < 0)
        {
            return [];
        }

        try
        {
            List<byte> content = [];
            byte[] buffer = new byte[READ_CHUNK];

            for (
                int count = UnixFiles.ReadSome(descriptor: descriptor, buffer: buffer, out _);
                count > 0;
                count = UnixFiles.ReadSome(descriptor: descriptor, buffer: buffer, out _)
            )
            {
                content.AddRange(buffer.AsSpan(start: 0, length: count));
            }

            return [.. content];
        }
        finally
        {
            _ = UnixFiles.CloseDescriptor(descriptor);
        }
    }

    // The names in a directory but . and .., each added with what is under it when it is a directory itself
    private static void AddEntries(byte[] root, byte[] relative, List<byte[]> paths)
    {
        byte[] directory = [.. root, .. relative.AsSpan(1)];

        foreach (byte[] entry in Names(directory))
        {
            byte[] path = [.. relative, (byte)'/', .. entry];
            paths.Add(path);
            ShellFileStatus? status = UnixFiles.StatusAt(
                directory: UnixFiles.WorkingDirectory,
                path: [.. root, .. path.AsSpan(1)],
                follow: false,
                out _
            );

            if (status is { IsDirectory: true })
            {
                AddEntries(root: root, relative: path, paths: paths);
            }
        }
    }

    private static IEnumerable<byte[]> Names(byte[] directory)
    {
        return (UnixFiles.DirectoryNames(directory) ?? []).Where(name =>
            !name.AsSpan().SequenceEqual("."u8) && !name.AsSpan().SequenceEqual(".."u8)
        );
    }

    // Read-only directories included, and names that are not UTF-8
    public static void Remove(DirectoryInfo root)
    {
        RemoveTree(Encoding.UTF8.GetBytes(root.FullName));
    }

    private static void RemoveTree(byte[] directory)
    {
        ShellFileStatus? status = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: directory,
            follow: false,
            out _
        );

        if (status is not { IsDirectory: true })
        {
            _ = UnixFiles.RemoveAt(directory: UnixFiles.WorkingDirectory, path: directory, flags: 0);

            return;
        }

        NativeMethods.ChangeMode(path: directory, mode: (int)(status.Value.Permissions | OWNER_ALL));

        foreach (byte[] name in Names(directory).ToList())
        {
            RemoveTree([.. directory, (byte)'/', .. name]);
        }

        _ = UnixFiles.RemoveAt(directory: UnixFiles.WorkingDirectory, path: directory, flags: REMOVE_DIRECTORY);
    }
}
