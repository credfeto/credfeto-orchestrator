using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers PullRequestBlockedSide's commands from tables and records each call, and each line, in turn as
// "<how> <path> <arguments>" (how: input, quiet, read, run, heredoc, gh-quiet for "2>/dev/null", gh-discard for
// ">/dev/null 2>&1"), "test-f <path>", "info <message>" or "warn <message>", the arguments space-separated; Inputs
// keeps what the input and heredoc calls got on their stdin, Environments what each command got
internal sealed class FakePullRequestBlockedSideTools : IPullRequestBlockedSideTools
{
    // The commands Find finds, by name
    public Dictionary<string, string> Found { get; } =
        new(StringComparer.Ordinal) { ["gh"] = "/bin/gh", ["cat"] = "/bin/cat" };

    // The predicate's answer and the image read's
    public ChildOutput Predicate { get; set; } = Output(status: 0, text: "abc\n");

    public ChildOutput Image { get; set; } = Output(status: 0, text: "def\n");

    // The state reads' answers, by query (env-unblock-attempts, invocations)
    public Dictionary<string, ChildOutput> Reads { get; } =
        new(StringComparer.Ordinal)
        {
            ["env-unblock-attempts"] = Output(status: 0, text: "0"),
            ["invocations"] = Output(status: 0, text: "0 0"),
        };

    // The status of each state write, by "<command>" or "mark <kind>", 0 when not given
    public Dictionary<string, int> Writes { get; } = [with(StringComparer.Ordinal)];

    // The paths [ -f ] finds a regular file at
    public HashSet<string> Files { get; } = [with(StringComparer.Ordinal)];

    public bool SameDirectory { get; set; } = true;

    public bool SameFiles { get; set; } = true;

    public bool Settings { get; set; } = true;

    public bool Runnable { get; set; } = true;

    public List<string> Calls { get; } = [];

    public List<string> Inputs { get; } = [];

    public List<IReadOnlyList<ReadOnlyMemory<byte>>> Environments { get; } = [];

    public static ChildOutput Output(int status, string text)
    {
        return new(Status: status, Started: true, Output: Encoding.UTF8.GetBytes(text));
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

    public bool SameStandardFiles(int child)
    {
        return this.SameFiles;
    }

    public bool SameSettings(int child)
    {
        return this.Settings;
    }

    public ChildOutput ReadFromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    )
    {
        this.Record(how: "input", path: path, arguments: arguments, environment: environment);
        this.Inputs.Add(Encoding.UTF8.GetString(input.Span));

        return this.Predicate;
    }

    public ChildOutput ReadQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Record(how: "quiet", path: path, arguments: arguments, environment: environment);

        return this.Image;
    }

    public ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Record(how: "read", path: path, arguments: arguments, environment: environment);
        string query = Encoding.UTF8.GetString(arguments[2].Span);

        return this.Reads[query];
    }

    public int RunFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Record(how: "run", path: path, arguments: arguments, environment: environment);
        string command = Encoding.UTF8.GetString(arguments[2].Span);
        string key = StringComparer.Ordinal.Equals(x: command, y: "mark")
            ? command + " " + Encoding.UTF8.GetString(arguments[^1].Span)
            : command;

        return this.Writes.TryGetValue(key: key, value: out int status) ? status : 0;
    }

    // cat: the body as its output
    public ChildOutput ReadHereDocument(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> body
    )
    {
        this.Record(how: "heredoc", path: path, arguments: arguments, environment: environment);
        this.Inputs.Add(Encoding.UTF8.GetString(body.Span));

        return new(Status: 0, Started: true, Output: body);
    }

    public int Run(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        bool discardOutput
    )
    {
        this.Record(
            how: discardOutput ? "gh-discard" : "gh-quiet",
            path: path,
            arguments: arguments,
            environment: environment
        );

        return 1;
    }

    public bool IsRegularFile(ReadOnlySpan<byte> path)
    {
        string text = Encoding.UTF8.GetString(path);
        this.Calls.Add("test-f " + text);

        return this.Files.Contains(text);
    }

    public void Info(ReadOnlySpan<byte> message)
    {
        this.Calls.Add("info " + Encoding.UTF8.GetString(message));
    }

    public void Warn(ReadOnlySpan<byte> message)
    {
        this.Calls.Add("warn " + Encoding.UTF8.GetString(message));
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
