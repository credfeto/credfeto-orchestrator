using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers PullRequestRead's commands from tables and records each call as "<how> <path> <arguments>" (how: capture,
// as-is-capture, piped, run), the arguments space-separated; Environments and Inputs keep what each call got
internal sealed class FakePullRequestReadTools : IPullRequestReadTools
{
    // The commands Find finds, by name
    public Dictionary<string, string> Found { get; } =
        new(StringComparer.Ordinal)
        {
            ["gh"] = "/bin/gh",
            ["sleep"] = "/bin/sleep",
            ["mktemp"] = "/bin/mktemp",
            ["rm"] = "/bin/rm",
        };

    // gh's answers in turn (then failure, status 1)
    public Queue<ChildOutput> GitHub { get; } = [];

    public ChildOutput Sleep { get; set; } = Output(status: 0, output: string.Empty);

    public ChildOutput MakeTemporary { get; set; } = Output(status: 0, output: "/tmp/tmp.fields\n");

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

    public ChildOutput CaptureAsIs(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Record(how: "as-is-capture", path: path, arguments: arguments, environment: environment);

        return path.SequenceEqual("/bin/sleep"u8) ? this.Sleep : this.MakeTemporary;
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

    public int RunAsIs(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Record(how: "run", path: path, arguments: arguments, environment: environment);

        return 0;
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
