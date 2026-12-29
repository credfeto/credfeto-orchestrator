using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers PullRequestRead's commands from tables and records each call as "<how> <path> <arguments>" (how: capture or
// piped), the arguments space-separated, and each step done in this process as the command it replaces ("sleep <n>",
// "mktemp", "rm -f <path>"); Environments and Inputs keep what each command got
internal sealed class FakePullRequestReadTools : IPullRequestReadTools
{
    // The commands Find finds, by name
    public Dictionary<string, string> Found { get; } = [with(StringComparer.Ordinal)];

    // The github-api pr view answers in turn (then failure, status 1)
    public Queue<ChildOutput> GitHub { get; } = [];

    // The file MakeTemporaryFile makes, or null when it fails
    public string? MakeTemporary { get; set; } = "/tmp/tmp.fields";

    public int ToolStatus { get; set; }

    public byte[]? ToolOutput { get; set; }

    public bool SameDirectory { get; set; } = true;

    public bool Runnable { get; set; } = true;

    public int HandedBack { get; set; } = 42;

    public List<string> Calls { get; } = [];

    public List<IReadOnlyList<ReadOnlyMemory<byte>>> Environments { get; } = [];

    public List<byte[]> Inputs { get; } = [];

    public byte[]? Content { get; private set; }

    public static ChildOutput Output(int status, string output)
    {
        return new(Status: status, Started: true, Output: Encoding.UTF8.GetBytes(output));
    }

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

    public ChildOutput Capture(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Record(how: "capture", path: path, arguments: arguments, environment: environment);

        return this.GitHub.Count > 0 ? this.GitHub.Dequeue() : Output(status: 1, output: string.Empty);
    }

    public ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        this.Calls.Add("sleep " + seconds.ToString(CultureInfo.InvariantCulture));

        return ValueTask.CompletedTask;
    }

    public byte[]? MakeTemporaryFile(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        this.Calls.Add("mktemp");

        return this.MakeTemporary is null ? null : Encoding.UTF8.GetBytes(this.MakeTemporary);
    }

    public void Remove(ReadOnlySpan<byte> path)
    {
        this.Calls.Add("rm -f " + Encoding.UTF8.GetString(path));
    }

    public int RunPipedToFile(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input,
        ReadOnlySpan<byte> file
    )
    {
        this.Record(how: "piped", path: path, arguments: arguments, environment: environment);
        this.Calls[^1] += " > " + Encoding.UTF8.GetString(file);
        this.Inputs.Add(input.ToArray());

        return this.ToolStatus;
    }

    public byte[]? ReadAll(ReadOnlySpan<byte> file)
    {
        return this.ToolOutput;
    }

    public int HandBack(ReadOnlySpan<byte> content)
    {
        this.Content = content.ToArray();

        return this.HandedBack;
    }

    private void Record(
        string how,
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Calls.Add(
            how
                + " "
                + Encoding.UTF8.GetString(path)
                + " "
                + string.Join(separator: ' ', values: arguments.Select(static a => Encoding.UTF8.GetString(a.Span)))
        );
        this.Environments.Add(environment);
    }
}
