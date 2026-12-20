using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers the start-up checks' commands from tables and records each call: "config <args>", "git <dir> <args>",
// "stop <socket> <user>", "behind <dir>", "discord <args>" (the arguments), "curl <args>", "record <dir> <path> <content>"
internal sealed class FakeStartUpTools : IStartUpTools
{
    public ToolAnswer RequiredTools { get; init; } = new(Status: 0, Output: ReadOnlyMemory<byte>.Empty);

    public ToolAnswer Env { get; init; } = new(Status: 0, Output: ReadOnlyMemory<byte>.Empty);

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

    public ValueTask<ToolAnswer> ConfigAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        this.Calls.Add(string.Join(separator: ' ', values: arguments));

        return ValueTask.FromResult(
            StringComparer.Ordinal.Equals(x: arguments[1], y: "env") ? this.Env : this.RequiredTools
        );
    }

    public ValueTask<ToolAnswer> GitAsync(
        string repository,
        IReadOnlyList<string> arguments,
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

    public ValueTask<ToolAnswer> CommitsBehindAsync(string repository, CancellationToken cancellationToken)
    {
        this.Calls.Add("behind " + repository);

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

    public ValueTask<int> CurlAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        string? path,
        string? home,
        IReadOnlyList<EnvExport> exports,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("curl " + Joined(arguments));
        this.CurlExports.Add(exports);

        return ValueTask.FromResult(this.CurlStatuses.Count > 0 ? this.CurlStatuses.Dequeue() : 0);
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

    public void Record(string directory, string path, ReadOnlyMemory<byte> content)
    {
        this.Calls.Add("record " + directory + " " + path + " " + Encoding.UTF8.GetString(content.Span));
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
