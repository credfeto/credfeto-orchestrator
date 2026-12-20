using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Unicode;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/podman's setup_cgroup_leaf, run by the tool after preload_ssh_keys (slice 113 of ~120 of #252), in its order and
// with its messages. The cgroup is cut -d: -f3 of /proc/self/cgroup through $(...); in a leaf of a system service
// (/system.slice/*/*) the service cgroup is the parent and nothing is written; directly in one (/system.slice/*) the
// "init" leaf is made with mkdir -p, every process of the service cgroup moved into it (one printf '%s\n' > of each
// word of $(cat cgroup.procs), failures ignored) and the cpu, memory, pids and io controllers enabled (each failed
// printf '+%s\n' > warned about); else nothing. The tool's PID is bash's, so moving the processes moves the oneshot
// it runs next. Returns PODMAN_CGROUP_PARENT as bash set it: empty when nothing was set.
public sealed class CgroupLeaf
{
    private static readonly byte[][] Controllers =
    [
        "cpu"u8.ToArray(),
        "memory"u8.ToArray(),
        "pids"u8.ToArray(),
        "io"u8.ToArray(),
    ];

    private readonly IBashLog _log;
    private readonly IStartUpTools _tools;

    public CgroupLeaf(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
    }

    // run check's refusal, so the tick stays in bash: a cgroup bash would read some other way in a UTF-8 locale (bytes
    // that are not UTF-8, which bash's ${svcgroup%/*} can misread there) or with a NUL (which $(...) drops, warning)
    public string? Refusal()
    {
        byte[]? content = this._tools.ReadFile(OwnCgroup);

        return content is null || Utf8.IsValid(content) && !content.AsSpan().Contains((byte)0)
            ? null
            : "the process's cgroup is not UTF-8";
    }

    public async ValueTask<byte[]> RunAsync(CancellationToken cancellationToken)
    {
        // svcgroup=$(cut -d: -f3 /proc/self/cgroup 2>/dev/null) || return 0
        byte[]? content = this._tools.ReadFile(OwnCgroup);

        if (content is null)
        {
            return [];
        }

        byte[] serviceGroup = CommandSubstitution.Text(Cut(content));

        if (!serviceGroup.AsSpan().StartsWith("/system.slice/"u8))
        {
            return [];
        }

        int last = serviceGroup.AsSpan("/system.slice/"u8.Length).LastIndexOf((byte)'/');

        if (last >= 0)
        {
            // /system.slice/*/*: ${svcgroup%/*}
            return serviceGroup[..("/system.slice/"u8.Length + last)];
        }

        return await this.MakeLeafAsync(serviceGroup: serviceGroup, cancellationToken: cancellationToken);
    }

    private async ValueTask<byte[]> MakeLeafAsync(byte[] serviceGroup, CancellationToken cancellationToken)
    {
        byte[] cgroupfsPath = [.. "/sys/fs/cgroup"u8, .. serviceGroup];
        byte[] leafDirectory = [.. cgroupfsPath, .. "/init"u8];

        if (this._tools.MakeDirectoryParents(leafDirectory) is not null)
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add("Cannot create leaf cgroup "u8)
                    .Add(leafDirectory)
                    .Add(" — container resource limits may not apply"u8)
                    .ToArray()
            );

            return [];
        }

        // pids=$(cat "${cgroupfs_path}/cgroup.procs" 2>/dev/null) || pids=""; for pid in ${pids}
        byte[]? processes = this._tools.ReadFile([.. cgroupfsPath, .. "/cgroup.procs"u8]);
        byte[] leafProcesses = [.. leafDirectory, .. "/cgroup.procs"u8];

        foreach (byte[] process in Words(processes is null ? [] : CommandSubstitution.Text(processes)))
        {
            _ = this._tools.Redirect(path: leafProcesses, content: [.. process, (byte)'\n']);
        }

        byte[] subtreeControl = [.. cgroupfsPath, .. "/cgroup.subtree_control"u8];

        // Each write is tried before any warning: they go to different places, so the order between them is not seen
        byte[][] notEnabled =
        [
            .. Controllers.Where(controller =>
                this._tools.Redirect(path: subtreeControl, content: [(byte)'+', .. controller, (byte)'\n']) is not null
            ),
        ];

        foreach (byte[] controller in notEnabled)
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add("Cannot enable "u8)
                    .Add(controller)
                    .Add(" controller in "u8)
                    .Add(serviceGroup)
                    .Add(" — container resource limits may not apply"u8)
                    .ToArray()
            );
        }

        return serviceGroup;
    }

    private static ReadOnlySpan<byte> OwnCgroup => "/proc/self/cgroup"u8;

    // cut -d: -f3: each line's third ':'-separated field (an empty line when it has fewer), a line with no ':' as it
    // is, each ended by a newline (one is added after a last line without it)
    public static byte[] Cut(ReadOnlySpan<byte> content)
    {
        List<byte> output = [];

        while (!content.IsEmpty)
        {
            int end = content.IndexOf((byte)'\n');
            ReadOnlySpan<byte> line = end < 0 ? content : content[..end];
            content = end < 0 ? [] : content[(end + 1)..];

            if (line.IndexOf((byte)':') < 0)
            {
                output.AddRange(line);
            }
            else
            {
                output.AddRange(Field(line: line, number: 3));
            }

            output.Add((byte)'\n');
        }

        return [.. output];
    }

    private static ReadOnlySpan<byte> Field(ReadOnlySpan<byte> line, int number)
    {
        for (int field = 1; field < number; ++field)
        {
            int colon = line.IndexOf((byte)':');

            if (colon < 0)
            {
                return [];
            }

            line = line[(colon + 1)..];
        }

        int next = line.IndexOf((byte)':');

        return next < 0 ? line : line[..next];
    }

    // The words of an unquoted ${pids} with IFS unset (space, tab and newline separate them; runs of them count as
    // one). The pattern characters in a word are not expanded as bash would expand them against the working
    // directory: the kernel's cgroup.procs holds only numbers.
    public static IReadOnlyList<byte[]> Words(ReadOnlySpan<byte> text)
    {
        List<byte[]> words = [];

        while (!text.IsEmpty)
        {
            int start = text.IndexOfAnyExcept((byte)' ', (byte)'\t', (byte)'\n');

            if (start < 0)
            {
                break;
            }

            text = text[start..];
            int end = text.IndexOfAny((byte)' ', (byte)'\t', (byte)'\n');
            words.Add(end < 0 ? text.ToArray() : text[..end].ToArray());
            text = end < 0 ? [] : text[end..];
        }

        return words;
    }
}
