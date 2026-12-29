using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers PullRequestBlockedNotice's commands from tables and records each call, and each line, in turn as
// "<how> <path> <arguments>" (how: capture, here, input, read, run, discard), "test-f <path>", "exists <path>",
// "dir <path>", "write <path>" or "warn <message>", the arguments space-separated; Inputs keeps what the here and
// input calls got on their stdin, Environments what each command got
internal sealed class FakePullRequestBlockedNoticeTools : IPullRequestBlockedNoticeTools
{
    // The commands Find finds, by name
    public Dictionary<string, string> Found { get; } = new(StringComparer.Ordinal) { ["curl"] = "/bin/curl" };

    // The github-api answers in turn (pr view, then the board's reads); failing once they are used up
    public Queue<ChildOutput> GitHub { get; } = new([Output(status: 0, text: "{\"title\":\"t\"}\n")]);

    // The tool's discord and checks answers, by their words after the command; the slice echoes its input and the
    // rest have the answers below when not given
    public Dictionary<string, ChildOutput> Texts { get; } = [with(StringComparer.Ordinal)];

    // The tool's discovery answers in turn; failing once they are used up
    public Queue<ChildOutput> Discovery { get; } = new();

    public ChildOutput Payload { get; set; } = Output(status: 0, text: "{\"embeds\":[]}\n");

    // curl's statuses in turn, 0 once they are used up
    public Queue<int> Posts { get; } = new();

    public HashSet<string> Files { get; } = [with(StringComparer.Ordinal)];

    public HashSet<string> Existing { get; } = [with(StringComparer.Ordinal)];

    public HashSet<string> Directories { get; } = [with(StringComparer.Ordinal), "/s d"];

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

    public ChildOutput Capture(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Record(how: "capture", path: path, arguments: arguments, environment: environment);

        return this.GitHub.TryDequeue(out ChildOutput? output) ? output : Output(status: 1, text: string.Empty);
    }

    public ChildOutput ReadHereString(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> text
    )
    {
        this.Record(how: "here", path: path, arguments: arguments, environment: environment);
        string input = Encoding.UTF8.GetString(text.Span);
        this.Inputs.Add(input);
        string words = string.Join(
            separator: ' ',
            values: arguments.Skip(1).Select(static a => Encoding.UTF8.GetString(a.Span))
        );

        if (this.Texts.TryGetValue(key: words, value: out ChildOutput? given))
        {
            return given;
        }

        return words switch
        {
            "discord item-field --field title" => Output(status: 0, text: "A title\n"),
            "discord item-field --field labels" => Output(status: 0, text: "[{\"name\":\"High\"}]\n"),
            "discord item-field --field last-comment-body" => Output(status: 0, text: "why\n"),
            "checks priority-for-labels" => Output(status: 0, text: "High"),
            _ => Output(status: 0, text: input + "\n"),
        };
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

        return this.Discovery.TryDequeue(out ChildOutput? output) ? output : Output(status: 3, text: string.Empty);
    }

    public ChildOutput ReadFromInputAsynchronously(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    )
    {
        this.Record(how: "async", path: path, arguments: arguments, environment: environment);
        this.Inputs.Add(Encoding.UTF8.GetString(input.Span));

        return this.Discovery.TryDequeue(out ChildOutput? output) ? output : Output(status: 3, text: string.Empty);
    }

    public ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Record(how: "read", path: path, arguments: arguments, environment: environment);

        return this.Payload;
    }

    public int Run(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        bool discardOutput
    )
    {
        this.Record(how: discardOutput ? "discard" : "run", path: path, arguments: arguments, environment: environment);

        return discardOutput && this.Posts.TryDequeue(out int status) ? status : 0;
    }

    public bool IsRegularFile(ReadOnlySpan<byte> path)
    {
        string text = Encoding.UTF8.GetString(path);
        this.Calls.Add("test-f " + text);

        return this.Files.Contains(text);
    }

    public bool Exists(ReadOnlySpan<byte> path)
    {
        string text = Encoding.UTF8.GetString(path);
        this.Calls.Add("exists " + text);

        return this.Existing.Contains(text);
    }

    public bool IsWritableDirectory(ReadOnlySpan<byte> path)
    {
        string text = Encoding.UTF8.GetString(path);
        this.Calls.Add("dir " + text);

        return this.Directories.Contains(text);
    }

    public void MakeDirectoryParents(ReadOnlySpan<byte> directory)
    {
        this.Calls.Add("mkdir -p " + Encoding.UTF8.GetString(directory));
    }

    public void WriteMarker(ReadOnlySpan<byte> path)
    {
        this.Calls.Add("write " + Encoding.UTF8.GetString(path));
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
