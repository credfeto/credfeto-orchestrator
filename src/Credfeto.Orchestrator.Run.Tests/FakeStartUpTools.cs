using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers the start-up checks' commands from tables and records each call: "config <args>", "git <dir> <args>",
// "stop <socket> <user>", "behind <dir>", "discord <args>" (the arguments), "<command> <args> >null|2>null" (curl, gpg,
// ssh-add and how their output went), "keys <socket>", "record <dir> <path> <content>", "mkdir <dir>",
// "write <path> <content>" (files read are not recorded)
internal sealed class FakeStartUpTools : IStartUpTools
{
    public ToolAnswer RequiredTools { get; init; } = new(Status: 0, Output: ReadOnlyMemory<byte>.Empty);

    public ToolAnswer Env { get; init; } = new(Status: 0, Output: ReadOnlyMemory<byte>.Empty);

    public ToolAnswer Validate { get; init; } = new(Status: 0, Output: ReadOnlyMemory<byte>.Empty);

    // config disk-space's answers in turn, then DiskSpace
    public Queue<ToolAnswer> DiskSpaceAnswers { get; } = [];

    public ToolAnswer DiskSpace { get; init; } = Answer(status: 0, output: "20971520\n");

    // What ReadFile reads: a path not here cannot be read
    public Dictionary<string, byte[]> Readable { get; } = [with(StringComparer.Ordinal)];

    // The directories mkdir -p cannot make, and the paths > cannot write
    public HashSet<string> Unmakeable { get; } = [with(StringComparer.Ordinal)];

    public HashSet<string> Unwritable { get; } = [with(StringComparer.Ordinal)];

    // Each command's status (gpg, ssh-add), 0 when not given
    public Dictionary<string, int> CommandStatuses { get; } = [with(StringComparer.Ordinal)];

    // agent ssh-key-state's status
    public int KeyState { get; init; }

    // The paths [ -S ] takes
    public HashSet<string> Sockets { get; } = [with(StringComparer.Ordinal)];

    public Dictionary<string, ToolAnswer> Git { get; } = [with(StringComparer.Ordinal)];

    public int StopStatus { get; init; }

    public Dictionary<string, string> Variables { get; } = [with(StringComparer.Ordinal)];

    public ToolAnswer Behind { get; init; } = new(Status: 1, Output: ReadOnlyMemory<byte>.Empty);

    public ToolAnswer Discord { get; init; } = Answer(status: 0, output: "{\"payload\":1}\n");

    // Each curl call's status in turn, 0 once they run out
    public Queue<int> CurlStatuses { get; } = [];

    public long Clock { get; init; } = 1_766_000_000;

    // The regular files and their contents
    public Dictionary<string, byte[]> Files { get; } = [with(StringComparer.Ordinal)];

    public List<IReadOnlyList<EnvExport>> CurlExports { get; } = [];

    public List<string> Calls { get; } = [];

    // The calls before the run lock's mkdir -p of the locks directory: the start-up checks' own
    public List<string> UpToLock
    {
        get
        {
            int index = this.Calls.FindIndex(static call =>
                call.StartsWith(value: "mkdir -p ", comparisonType: StringComparison.Ordinal)
                && call.EndsWith(value: "/locks", comparisonType: StringComparison.Ordinal)
            );

            return index < 0 ? this.Calls : this.Calls[..index];
        }
    }

    public ValueTask<ToolAnswer> ConfigAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        this.Calls.Add(string.Join(separator: ' ', values: arguments));

        return ValueTask.FromResult(
            arguments[1] switch
            {
                "env" => this.Env,
                "validate" => this.Validate,
                "disk-space" => this.DiskSpaceAnswers.Count > 0 ? this.DiskSpaceAnswers.Dequeue() : this.DiskSpace,
                _ => this.RequiredTools,
            }
        );
    }

    public ValueTask<ToolAnswer> GitAsync(
        string repository,
        IReadOnlyList<string> arguments,
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("git " + repository + " " + string.Join(separator: ' ', values: arguments));

        return ValueTask.FromResult(
            this.Git.TryGetValue(key: repository, out ToolAnswer? answer)
                ? answer
                : new(Status: 128, Output: ReadOnlyMemory<byte>.Empty)
        );
    }

    public ValueTask<int> StopSshAgentAsync(string socket, string user, CancellationToken cancellationToken)
    {
        this.Calls.Add("stop " + socket + " " + user);

        return ValueTask.FromResult(this.StopStatus);
    }

    public string? Variable(string name)
    {
        return this.Variables.GetValueOrDefault(name);
    }

    public ValueTask<ToolAnswer> CommitsBehindAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("behind " + values.CheckoutDirectory);

        return ValueTask.FromResult(this.Behind);
    }

    public ValueTask<ToolAnswer> DiscordAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add(Joined(arguments));

        return ValueTask.FromResult(this.Discord);
    }

    public ValueTask<int> CommandAsync(ChildCommand command, CancellationToken cancellationToken)
    {
        this.Calls.Add(command.Name + " " + Joined(command.Arguments) + (command.DiscardOutput ? " >null" : " 2>null"));

        if (StringComparer.Ordinal.Equals(x: command.Name, y: "curl"))
        {
            this.CurlExports.Add(command.Settings.Exports);

            return ValueTask.FromResult(this.CurlStatuses.Count > 0 ? this.CurlStatuses.Dequeue() : 0);
        }

        return ValueTask.FromResult(this.CommandStatuses.GetValueOrDefault(command.Name));
    }

    public ValueTask<int> SshKeyStateAsync(ReadOnlyMemory<byte> socket, CancellationToken cancellationToken)
    {
        this.Calls.Add("keys " + Encoding.UTF8.GetString(socket.Span));

        return ValueTask.FromResult(this.KeyState);
    }

    public bool IsSocket(ReadOnlyMemory<byte> path)
    {
        return this.Sockets.Contains(Encoding.UTF8.GetString(path.Span));
    }

    public uint EffectiveUserId()
    {
        return 1000;
    }

    public long Now()
    {
        return this.Clock;
    }

    public bool IsRegularFile(string path)
    {
        return this.Files.ContainsKey(path);
    }

    public byte[] ReadFirstLine(string path)
    {
        byte[] content = this.Files[path];
        int end = Array.IndexOf(array: content, value: (byte)'\n');

        return end < 0 ? content : content[..end];
    }

    public byte[]? ReadFile(ReadOnlySpan<byte> path)
    {
        return this.Readable.GetValueOrDefault(Encoding.UTF8.GetString(path));
    }

    public string? MakeDirectoryParents(ReadOnlySpan<byte> directory)
    {
        string name = Encoding.UTF8.GetString(directory);
        this.Calls.Add("mkdir " + name);

        return this.Unmakeable.Contains(name) ? "cannot" : null;
    }

    public string? Redirect(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content)
    {
        string name = Encoding.UTF8.GetString(path);
        this.Calls.Add("write " + name + " " + Encoding.UTF8.GetString(content));

        return this.Unwritable.Contains(name) ? "cannot" : null;
    }

    public Dictionary<string, string> Assigned { get; } = [with(StringComparer.Ordinal)];

    public void Assign(string name, ReadOnlyMemory<byte> value)
    {
        this.Assigned[name] = Encoding.UTF8.GetString(value.Span);
    }

    public void Record(string directory, string path, ReadOnlyMemory<byte> content)
    {
        this.Calls.Add("record " + directory + " " + path + " " + Encoding.UTF8.GetString(content.Span));
    }

    // Each state query's or write's answer (by its name), status 0 and nothing printed when not given
    public Dictionary<string, ToolAnswer> State { get; } = [with(StringComparer.Ordinal)];

    // How each descriptor is open, closed when not given
    public Dictionary<int, DescriptorUse> Descriptors { get; } = [];

    // Each descriptor's flock errno, 0 (locked) when not given; the paths > cannot open
    public Dictionary<int, int> LockErrors { get; } = [];

    public HashSet<string> Unopenable { get; } = [with(StringComparer.Ordinal)];

    // The directories and their entries
    public Dictionary<string, string[]> Directories { get; } = [with(StringComparer.Ordinal)];

    public ValueTask<ToolAnswer> StateAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        this.Calls.Add(string.Join(separator: ' ', values: arguments));

        return ValueTask.FromResult(
            this.State.TryGetValue(key: arguments[1], out ToolAnswer? answer)
                ? answer
                : new(Status: 0, Output: ReadOnlyMemory<byte>.Empty)
        );
    }

    public MakeDirectoryFailure? MakeDirectoryParentsFailure(ReadOnlySpan<byte> directory)
    {
        string name = Encoding.UTF8.GetString(directory);
        this.Calls.Add("mkdir -p " + name);

        return this.Unmakeable.Contains(name)
            ? new(Path: directory.ToArray(), Shown: directory.ToArray(), Error: 13, Stat: false)
            : null;
    }

    public DescriptorUse Descriptor(int descriptor)
    {
        return this.Descriptors.GetValueOrDefault(key: descriptor, defaultValue: DescriptorUse.CLOSED);
    }

    public int OpenForWriting(ReadOnlySpan<byte> path, int? at, out int error)
    {
        string name = Encoding.UTF8.GetString(path);
        this.Calls.Add(
            "open " + name + (at is null ? string.Empty : " at " + at.Value.ToString(CultureInfo.InvariantCulture))
        );

        if (this.Unopenable.Contains(name))
        {
            error = 13;

            return -1;
        }

        error = 0;
        int placed = at
            ?? Enumerable.Range(start: 10, count: 100).First(free => this.Descriptor(free) == DescriptorUse.CLOSED);
        this.Descriptors[placed] = DescriptorUse.INHERITED;

        return placed;
    }

    public int LockExclusive(int descriptor)
    {
        this.Calls.Add("flock " + descriptor.ToString(CultureInfo.InvariantCulture));

        if (this.LockErrors.TryGetValue(key: descriptor, out int error))
        {
            return error;
        }

        // EBADF for a descriptor that is not open
        return this.Descriptor(descriptor) == DescriptorUse.CLOSED ? 9 : 0;
    }

    public void CloseDescriptor(int descriptor)
    {
        this.Calls.Add("close " + descriptor.ToString(CultureInfo.InvariantCulture));
        this.Descriptors.Remove(descriptor);
    }

    public IReadOnlyList<string>? Entries(string directory)
    {
        return this.Directories.GetValueOrDefault(directory);
    }

    public bool IsDirectory(string path)
    {
        return this.Directories.ContainsKey(path);
    }

    public static ToolAnswer Answer(int status, string output)
    {
        return new(Status: status, Output: Encoding.UTF8.GetBytes(output));
    }

    private static string Joined(IReadOnlyList<ReadOnlyMemory<byte>> arguments)
    {
        return string.Join(separator: ' ', values: arguments.Select(static a => Encoding.UTF8.GetString(a.Span)));
    }
}
