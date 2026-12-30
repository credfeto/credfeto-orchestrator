using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers PullRequestBlocked's commands from tables and records each call, and each warning, in turn as
// "<how> <path> <arguments>" (how: read, run or quiet, the live labels read) or "warn <message>", the arguments space-separated; Environments keeps what each command got
internal sealed class FakePullRequestBlockedTools : IPullRequestBlockedTools
{
    // The commands Find finds, by name
    public Dictionary<string, string> Found { get; } = [with(StringComparer.Ordinal)];

    // state marker's status
    public int Marker { get; set; } = 1;

    // The status of each state write, by "<command> <kind>" (save-invocations alone), 0 when not given
    public Dictionary<string, int> Writes { get; } = [with(StringComparer.Ordinal)];

    // What the live labels read prints
    public string Labels { get; set; } = "true\n";

    public bool SameDirectory { get; set; } = true;

    public bool SameFiles { get; set; } = true;

    public bool Settings { get; set; } = true;

    public bool Runnable { get; set; } = true;

    public List<string> Calls { get; } = [];

    public List<IReadOnlyList<ReadOnlyMemory<byte>>> Environments { get; } = [];

    public bool SameWorkingDirectory(int child)
    {
        return this.SameDirectory;
    }

    public byte[]? Find(IReadOnlyList<string> directories, string name)
    {
        return this.Found.TryGetValue(key: name, value: out string? path) ? Encoding.UTF8.GetBytes(path) : null;
    }

    public bool CanRun(ReadOnlySpan<byte> path)
    {
        return this.Runnable;
    }

    public bool SameStandardFiles(int child)
    {
        return this.SameFiles;
    }

    public bool SameSettings(int child)
    {
        return this.Settings;
    }

    public ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Calls.Add("read " + Command(path: path, arguments: arguments));
        this.Environments.Add(environment);

        return new(Status: this.Marker, Started: true, Output: "ignored\n"u8.ToArray());
    }

    public int RunFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Calls.Add("run " + Command(path: path, arguments: arguments));
        this.Environments.Add(environment);
        string command = Encoding.UTF8.GetString(arguments[2].Span);
        bool clear = StringComparer.Ordinal.Equals(x: command, y: "clear");
        string key =
            clear && arguments.Count > 10 ? command + " " + Encoding.UTF8.GetString(arguments[10].Span) : command;

        return this.Writes.TryGetValue(key: key, value: out int status) ? status : 0;
    }

    public ChildOutput ReadQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Calls.Add("quiet " + Command(path: path, arguments: arguments));
        this.Environments.Add(environment);

        return new(Status: 0, Started: true, Output: Encoding.UTF8.GetBytes(this.Labels));
    }

    public void Warn(ReadOnlySpan<byte> message)
    {
        this.Calls.Add("warn " + Encoding.UTF8.GetString(message));
    }

    private static string Command(ReadOnlySpan<byte> path, IReadOnlyList<ReadOnlyMemory<byte>> arguments)
    {
        return Encoding.UTF8.GetString(path)
            + " "
            + string.Join(separator: ' ', values: arguments.Select(static a => Encoding.UTF8.GetString(a.Span)));
    }
}
