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
// "stop <socket> <user>", "behind <dir>", "discord <args>" (the arguments), "post <payload> <url>", "<command> <args> >null|2>null" (gpg
// and how its output went), "preload" (the ssh-add -q preload), "keys <socket>", "record <dir> <path> <content>", "mkdir <dir>",
// "write <path> <content>" (files read are not recorded), "tool <args>" (the tool run as a process, slice 115 of ~122;
// a command run with a here-string on its stdin ends " <here")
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

    // Each command's status (gpg), 0 when not given
    public Dictionary<string, int> CommandStatuses { get; } = [with(StringComparer.Ordinal)];

    // agent ssh-key-state's status
    public int KeyState { get; init; }

    // The ssh-add -q preload's status
    public int PreloadStatus { get; init; }

    // The paths [ -S ] takes
    public HashSet<string> Sockets { get; } = [with(StringComparer.Ordinal)];

    public Dictionary<string, ToolAnswer> Git { get; } = [with(StringComparer.Ordinal)];

    public int StopStatus { get; init; }

    public Dictionary<string, string> Variables { get; } = [with(StringComparer.Ordinal)];

    public ToolAnswer Behind { get; init; } = new(Status: 1, Output: ReadOnlyMemory<byte>.Empty);

    public ToolAnswer Discord { get; init; } = Answer(status: 0, output: "{\"payload\":1}\n");

    // Each webhook post's status in turn, 0 once they run out
    public Queue<int> WebhookStatuses { get; } = [];

    public long Clock { get; init; } = 1_766_000_000;

    // The regular files and their contents
    public Dictionary<string, byte[]> Files { get; } = [with(StringComparer.Ordinal)];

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

    public ValueTask<int> PostWebhookAsync(
        ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> url,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("post " + Encoding.UTF8.GetString(payload.Span) + " " + Encoding.UTF8.GetString(url.Span));

        return ValueTask.FromResult(this.WebhookStatuses.Count > 0 ? this.WebhookStatuses.Dequeue() : 0);
    }

    public ValueTask<int> CommandAsync(ChildCommand command, CancellationToken cancellationToken)
    {
        string redirection = command.DiscardOutput ? " >null" : " 2>null";
        string input = command.Input is null ? string.Empty : " <here";
        this.Calls.Add(
            command.Name + " " + Joined(command.Arguments) + (command.AsIs ? string.Empty : redirection) + input
        );

        return ValueTask.FromResult(this.CommandStatuses.GetValueOrDefault(command.Name));
    }

    // The tool's answers as a process by its first two arguments ("discovery github-gate", "github repo-invitations",
    // "github whoami"), each in turn, the last kept; with none, nothing for the gate and the invitations and "steward"
    // for the login
    public Dictionary<string, Queue<ToolAnswer>> ToolAnswers { get; } = [with(StringComparer.Ordinal)];

    public ValueTask<ToolAnswer> ToolReadAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("tool " + Joined(arguments));
        string key = Encoding.UTF8.GetString(arguments[0].Span) + " " + Encoding.UTF8.GetString(arguments[1].Span);

        if (this.ToolAnswers.TryGetValue(key: key, value: out Queue<ToolAnswer>? answers) && answers.Count > 0)
        {
            return ValueTask.FromResult(answers.Count > 1 ? answers.Dequeue() : answers.Peek());
        }

        return ValueTask.FromResult(
            StringComparer.Ordinal.Equals(x: key, y: "github whoami")
                ? Answer(status: 0, output: "steward\n")
                : new ToolAnswer(Status: 0, Output: ReadOnlyMemory<byte>.Empty)
        );
    }

    // The file $(mktemp) makes (slice 116 of ~122), or null when it fails
    public string? Mktemp { get; init; } = "/tmp/tmp.q";

    public byte[]? MakeTemporaryFile()
    {
        this.Calls.Add("$(mktemp)");

        return this.Mktemp is null ? null : Encoding.UTF8.GetBytes(this.Mktemp);
    }

    public void Remove(ReadOnlySpan<byte> path)
    {
        this.Calls.Add("rm -f " + Encoding.UTF8.GetString(path));
    }

    public ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        this.Calls.Add("sleep " + seconds.ToString(CultureInfo.InvariantCulture));

        return ValueTask.CompletedTask;
    }

    public string? Touch(ReadOnlySpan<byte> path)
    {
        this.Calls.Add("touch " + Encoding.UTF8.GetString(path));

        return null;
    }

    // The descriptor the work queue's answer is handed back on (-1: it cannot be opened again)
    public int HandBackDescriptor { get; init; } = 10;

    // The work-queue answer with no ToolAnswers for it: an empty list
    public const string EMPTY_QUEUE = "ok\00\0[]\00\0";

    // The tool's answer by its first two arguments, as ToolReadAsync, written to the file (none written for a path the
    // test lists as unwritable: status 1, as bash's failed redirection)
    public ValueTask<int> ToolToFileAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        StartUpValues values,
        EnvSettings settings,
        ReadOnlyMemory<byte> path,
        CancellationToken cancellationToken
    )
    {
        string name = Encoding.UTF8.GetString(path.Span);
        this.Calls.Add("tool " + Joined(arguments) + " >" + name);

        if (this.Unwritable.Contains(name))
        {
            return ValueTask.FromResult(1);
        }

        string key = Encoding.UTF8.GetString(arguments[0].Span) + " " + Encoding.UTF8.GetString(arguments[1].Span);
        ToolAnswer answer = Answer(status: 0, output: EMPTY_QUEUE);

        if (this.ToolAnswers.TryGetValue(key: key, value: out Queue<ToolAnswer>? answers) && answers.Count > 0)
        {
            answer = answers.Count > 1 ? answers.Dequeue() : answers.Peek();
        }
        this.Files[name] = answer.Output.ToArray();

        return ValueTask.FromResult(answer.Status);
    }

    public byte[]? ReadAll(ReadOnlySpan<byte> path)
    {
        return this.Files.TryGetValue(key: Encoding.UTF8.GetString(path), value: out byte[]? content) ? content : null;
    }

    public int OpenForHandBack(ReadOnlySpan<byte> path)
    {
        this.Calls.Add("hand-back " + Encoding.UTF8.GetString(path));

        return this.HandBackDescriptor;
    }

    public bool KeepsAcrossExec { get; init; } = true;

    public bool KeepAcrossExec(int descriptor)
    {
        this.Calls.Add("keep " + descriptor.ToString(CultureInfo.InvariantCulture));

        return this.KeepsAcrossExec;
    }

    // Here-strings as descriptors from 1000, each its text and how far the loop has read it; not recorded as calls
    private readonly Dictionary<int, (byte[] Text, int Read)> _hereStrings = [];

    // OpenHereString fails (bash could make neither a pipe nor a temporary file)
    public bool HereStringFails { get; init; }

    // The here-strings opened, in turn, and those still open
    public List<string> HereStrings { get; } = [];

    public int OpenHereStringsLeft => this._hereStrings.Count;

    public int OpenHereString(ReadOnlySpan<byte> content, EnvSettings settings)
    {
        if (this.HereStringFails)
        {
            return -1;
        }

        int descriptor = 1000 + this.HereStrings.Count;
        this.HereStrings.Add(Encoding.UTF8.GetString(content));
        this._hereStrings[descriptor] = (content.ToArray(), 0);

        return descriptor;
    }

    public byte[]? ReadHereStringLine(int descriptor)
    {
        (byte[] text, int read) = this._hereStrings[descriptor];
        int end = Array.IndexOf(array: text, value: (byte)'\n', startIndex: read);

        if (end < 0)
        {
            this._hereStrings[descriptor] = (text, text.Length);

            return null;
        }

        this._hereStrings[descriptor] = (text, end + 1);

        return [.. text.AsSpan(start: read, length: end - read).ToArray().Where(static b => b != 0)];
    }

    public void CloseHereString(int descriptor)
    {
        this._hereStrings.Remove(descriptor);
    }

    public ReadOnlyMemory<byte>? VariableBytes(string name)
    {
        return this.Variables.TryGetValue(key: name, value: out string? value) ? Encoding.UTF8.GetBytes(value) : null;
    }

    // ASCII patterns and texts only, as the tests give them
    public bool Matches(ReadOnlySpan<byte> pattern, ReadOnlySpan<byte> text)
    {
        return System.Text.RegularExpressions.Regex.IsMatch(
            input: Encoding.UTF8.GetString(text),
            pattern: Encoding.ASCII.GetString(pattern),
            options: System.Text.RegularExpressions.RegexOptions.CultureInvariant,
            matchTimeout: TimeSpan.FromSeconds(1)
        );
    }

    public ValueTask<int> SshKeyStateAsync(ReadOnlyMemory<byte> socket, CancellationToken cancellationToken)
    {
        this.Calls.Add("keys " + Encoding.UTF8.GetString(socket.Span));

        return ValueTask.FromResult(this.KeyState);
    }

    public ValueTask<int> PreloadSshKeysAsync(EnvSettings settings, CancellationToken cancellationToken)
    {
        this.Calls.Add("preload");

        return ValueTask.FromResult(this.PreloadStatus);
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
