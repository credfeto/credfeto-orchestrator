using System;
using System.Buffers;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using Credfeto.Orchestrator.Agents;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The files ssh-add -q reads while it preloads the default keys, read in this process as it reads them (ISshKeyFiles).
// The home directory is the first /etc/passwd entry with the real user's id (glibc's files source, where the hosts keep
// their users); a user only another name service knows has none, so the preload finds no user, as ssh-add with no
// passwd entry does.
[SupportedOSPlatform("linux")]
public sealed class UnixSshKeyFiles : ISshKeyFiles
{
    private const string PASSWD = "/etc/passwd";
    private const int OPEN_READ_ONLY_CLOSE_ON_EXEC = 0x80000;
    private const uint GROUP_AND_OTHER_BITS = 0x3F;
    private const ulong MAX_FILE_BYTES = 0x8000000;
    private const int READ_CHUNK = 4096;
    private const int HOME_FIELD = 5;

    private readonly TimeProvider _time;

    public UnixSshKeyFiles(TimeProvider time)
    {
        this._time = time;
    }

    public byte[]? HomeDirectory()
    {
        byte[] passwd;

        try
        {
            passwd = File.ReadAllBytes(PASSWD);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        byte[] uid = Encoding.ASCII.GetBytes(UnixFiles.RealUser().ToString(CultureInfo.InvariantCulture));

        foreach (Range line in passwd.AsSpan().Split((byte)'\n'))
        {
            byte[]? home = Home(entry: passwd.AsSpan(line), uid: uid);

            if (home is not null)
            {
                return home;
            }
        }

        return null;
    }

    public bool Exists(ReadOnlySpan<byte> path)
    {
        return UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path, follow: true, error: out _)
            is not null;
    }

    public byte[]? ReadPrivateKey(ReadOnlySpan<byte> path)
    {
        return Load(path: path, checkPermissions: true);
    }

    public byte[]? ReadFile(ReadOnlySpan<byte> path)
    {
        return Load(path: path, checkPermissions: false);
    }

    public byte[]? ReadPublicKey(ReadOnlySpan<byte> path)
    {
        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: OPEN_READ_ONLY_CLOSE_ON_EXEC,
            mode: 0,
            error: out _
        );

        if (descriptor < 0)
        {
            return null;
        }

        try
        {
            ShellFileStatus? status = UnixFiles.StatusOf(descriptor: descriptor, error: out _);

            if (status is { IsRegularFile: true } && status.Value.Size > MAX_FILE_BYTES)
            {
                return null;
            }

            // getline stops at a read error, having given the lines before it
            return ReadAll(descriptor: descriptor, failed: out _);
        }
        finally
        {
            _ = UnixFiles.CloseDescriptor(descriptor);
        }
    }

    public long Now()
    {
        return this._time.GetUtcNow().ToUnixTimeSeconds();
    }

    // name:password:uid:gid:gecos:home:shell, the home of the entry with the id
    private static byte[]? Home(ReadOnlySpan<byte> entry, ReadOnlySpan<byte> uid)
    {
        int field = 0;

        foreach (Range part in entry.Split((byte)':'))
        {
            ReadOnlySpan<byte> value = entry[part];

            if (field == 2 && !value.SequenceEqual(uid))
            {
                return null;
            }

            if (field == HOME_FIELD)
            {
                return value.ToArray();
            }

            field++;
        }

        return null;
    }

    // open(2), sshkey_perm_ok when asked, then sshbuf_load_fd
    private static byte[]? Load(ReadOnlySpan<byte> path, bool checkPermissions)
    {
        int descriptor = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: OPEN_READ_ONLY_CLOSE_ON_EXEC,
            mode: 0,
            error: out _
        );

        if (descriptor < 0)
        {
            return null;
        }

        try
        {
            ShellFileStatus? status = UnixFiles.StatusOf(descriptor: descriptor, error: out _);

            if (
                status is null
                || checkPermissions
                    && status.Value.Owner == UnixFiles.RealUser()
                    && (status.Value.Mode & GROUP_AND_OTHER_BITS) != 0
                || status.Value.IsRegularFile && status.Value.Size > MAX_FILE_BYTES
            )
            {
                return null;
            }

            byte[] content = ReadAll(descriptor: descriptor, failed: out bool failed);

            return
                failed
                || (ulong)content.Length > MAX_FILE_BYTES
                || status.Value.IsRegularFile && status.Value.Size != (ulong)content.Length
                ? null
                : content;
        }
        finally
        {
            _ = UnixFiles.CloseDescriptor(descriptor);
        }
    }

    private static byte[] ReadAll(int descriptor, out bool failed)
    {
        ArrayBufferWriter<byte> content = new();

        while (true)
        {
            int count = UnixFiles.ReadSome(descriptor: descriptor, buffer: content.GetSpan(READ_CHUNK), error: out _);

            if (count <= 0)
            {
                failed = count < 0;

                return content.WrittenSpan.ToArray();
            }

            content.Advance(count);

            // sshbuf_load_fd gives up once it holds more than it may
            if ((ulong)content.WrittenCount > MAX_FILE_BYTES)
            {
                failed = true;

                return [];
            }
        }
    }
}
