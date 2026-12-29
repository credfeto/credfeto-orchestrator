using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers PullRequestRest's commands and records each call, file write, info and warn line in turn: a command as "<io>
// <path> <arguments>" (io three letters: stdin i inherited, n /dev/null, b piped bytes, d a here-string; stdout i, n, c
// captured; stderr i, n, o the same as stdout; then "&" when asynchronous), the arguments space-separated; a write as
// "write <path> <content>"; "info <message>" and "warn <message>". Answers holds the outputs by the start of the call's
// text (the longest matching start wins; each queue gives its outputs in turn, the last again and again); any other
// command exits 0 printing nothing. A step done in this process is recorded as the command it replaces: "date +%s"
// (answering Clock), "sleep <seconds>", "mktemp --suffix=.json" (a new name, /tmp/f1, /tmp/f2 and so on), "rm -f
// <paths>", "mkdir -p <directory>" and "cat <path>" (its answer, else the file's content). Inputs keeps what each piped
// or here-string call got on its stdin, Environments what each command got, Files the files the run's tests and reads
// see
internal sealed class FakePullRequestRestTools : IPullRequestRestTools
{
    public const string TOOL = "/opt/tool";

    // The commands Find finds, by name: ORCHESTRATOR_CMD and every command the path runs, in /bin
    public Dictionary<string, string> Found { get; } = Commands();

    public Dictionary<string, Queue<ChildOutput>> Answers { get; } = [with(StringComparer.Ordinal)];

    // Regular files by path and their content
    public Dictionary<string, byte[]> Files { get; } = [with(StringComparer.Ordinal)];

    // Paths a write to fails
    public HashSet<string> FailingWrites { get; } = [with(StringComparer.Ordinal)];

    // Directories that are there, writable or not
    public Dictionary<string, bool> Directories { get; } = [with(StringComparer.Ordinal)];

    // What date +%s answers
    public long Clock { get; set; } = 1700000000;

    public bool SameDirectory { get; set; } = true;

    public bool SameFiles { get; set; } = true;

    public bool Settings { get; set; } = true;

    public bool Runnable { get; set; } = true;

    public bool HereStrings { get; set; } = true;

    public int PipelineStatus { get; set; }

    // What HandBack was given last, and the descriptor it answers (-1: it could not make the file)
    public byte[]? HandedBack { get; private set; }

    public int HandBackDescriptor { get; set; } = 9;

    public List<string> Calls { get; } = [];

    public List<string> Inputs { get; } = [];

    public List<IReadOnlyList<ReadOnlyMemory<byte>>> Environments { get; } = [];

    private readonly Dictionary<int, byte[]> _hereStrings = [];

    private int _nextDescriptor = 20;

    private int _temporaries;

    public static ChildOutput Output(int status, string text)
    {
        return new(Status: status, Started: true, Output: Encoding.UTF8.GetBytes(text));
    }

    // Answers every call whose text starts with start with these outputs in turn
    public FakePullRequestRestTools Answer(string start, params ChildOutput[] outputs)
    {
        this.Answers[start] = new(outputs);

        return this;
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

    public ChildOutput Shell(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ShellIo io
    )
    {
        string call = How(io) + " " + Encoding.UTF8.GetString(path) + " " + Join(arguments);
        this.Calls.Add(call);
        this.Environments.Add(environment);

        if (io.Input == ShellInput.Bytes)
        {
            this.Inputs.Add(Encoding.UTF8.GetString(io.Bytes.Span));
        }
        else if (io.Input == ShellInput.Descriptor)
        {
            this.Inputs.Add(Encoding.UTF8.GetString(this._hereStrings[io.Descriptor]));
        }

        return this.Respond(call);
    }

    public long Now()
    {
        this.Calls.Add("date +%s");

        return this.Clock;
    }

    public ValueTask PauseAsync(ReadOnlyMemory<byte> seconds, CancellationToken cancellationToken)
    {
        this.Calls.Add("sleep " + Encoding.UTF8.GetString(seconds.Span));

        return ValueTask.CompletedTask;
    }

    // A new name each time, /tmp/f1, /tmp/f2 and so on; null when it is answered with a failure
    public byte[]? MakeTemporaryFile(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        const string call = "mktemp --suffix=.json";
        this.Calls.Add(call);

        return this.HasAnswer(call) && this.Respond(call).Status != 0
            ? null
            : Encoding.UTF8.GetBytes("/tmp/f" + (++this._temporaries).ToString(CultureInfo.InvariantCulture));
    }

    public void Remove(IReadOnlyList<ReadOnlyMemory<byte>> paths)
    {
        this.Calls.Add("rm -f " + Join(paths));
    }

    public bool MakeDirectoryParents(ReadOnlySpan<byte> directory)
    {
        string call = "mkdir -p " + Encoding.UTF8.GetString(directory);
        this.Calls.Add(call);

        return this.Respond(call).Status == 0;
    }

    // What the answer for "cat <path>" printed, as $(...) keeps it; else the file's content so kept
    public ValueTask<byte[]> ReadTextAsync(ReadOnlyMemory<byte> path, CancellationToken cancellationToken)
    {
        string name = Encoding.UTF8.GetString(path.Span);
        string call = "cat " + name;
        this.Calls.Add(call);

        if (this.HasAnswer(call))
        {
            return ValueTask.FromResult(Kept(this.Respond(call).Output.ToArray()));
        }

        return ValueTask.FromResult(this.Files.TryGetValue(key: name, value: out byte[]? content) ? Kept(content) : []);
    }

    public int Pipeline(
        ReadOnlyMemory<byte>? left,
        IReadOnlyList<ReadOnlyMemory<byte>> leftArguments,
        IReadOnlyList<ReadOnlyMemory<byte>> leftEnvironment,
        ReadOnlySpan<byte> right,
        IReadOnlyList<ReadOnlyMemory<byte>> rightArguments,
        IReadOnlyList<ReadOnlyMemory<byte>> rightEnvironment
    )
    {
        string leftPath = left is { } found ? Encoding.UTF8.GetString(found.Span) : "(not found)";
        this.Calls.Add(
            "pipe "
                + leftPath
                + " "
                + Join(leftArguments)
                + " | "
                + Encoding.UTF8.GetString(right)
                + " "
                + Join(rightArguments)
        );
        this.Environments.Add(leftEnvironment);
        this.Environments.Add(rightEnvironment);

        return this.PipelineStatus;
    }

    public int OpenHereString(ReadOnlySpan<byte> content, IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        if (!this.HereStrings)
        {
            return -1;
        }

        int descriptor = this._nextDescriptor++;
        this._hereStrings[descriptor] = [.. content, (byte)'\n'];

        return descriptor;
    }

    public void Close(int descriptor)
    {
        _ = this._hereStrings.Remove(descriptor);
    }

    public bool IsRegularFile(ReadOnlySpan<byte> path)
    {
        return this.Files.ContainsKey(Encoding.UTF8.GetString(path));
    }

    public bool Exists(ReadOnlySpan<byte> path)
    {
        string name = Encoding.UTF8.GetString(path);

        return this.Files.ContainsKey(name) || this.Directories.ContainsKey(name);
    }

    public bool IsWritableDirectory(ReadOnlySpan<byte> path)
    {
        return this.Directories.TryGetValue(key: Encoding.UTF8.GetString(path), value: out bool writable) && writable;
    }

    public byte[]? ReadFirstLine(ReadOnlySpan<byte> path)
    {
        if (
            !this.Files.TryGetValue(key: Encoding.UTF8.GetString(path), value: out byte[]? content)
            || content.Length == 0
        )
        {
            return null;
        }

        int newline = Array.IndexOf(array: content, value: (byte)'\n');
        byte[] line = newline < 0 ? content : content[..newline];

        return [.. line.Where(static b => b != 0)];
    }

    public bool WriteFile(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content)
    {
        string name = Encoding.UTF8.GetString(path);
        this.Calls.Add("write " + name + " " + Encoding.UTF8.GetString(content));

        if (this.FailingWrites.Contains(name))
        {
            return false;
        }

        this.Files[name] = content.ToArray();

        return true;
    }

    public void Info(ReadOnlySpan<byte> message)
    {
        this.Calls.Add("info " + Encoding.UTF8.GetString(message));
    }

    public void Warn(ReadOnlySpan<byte> message)
    {
        this.Calls.Add("warn " + Encoding.UTF8.GetString(message));
    }

    public int HandBack(ReadOnlySpan<byte> content)
    {
        this.HandedBack = content.ToArray();

        return this.HandBackDescriptor;
    }

    private bool HasAnswer(string call)
    {
        return this.Answers.Keys.Any(key => call.StartsWith(value: key, comparisonType: StringComparison.Ordinal));
    }

    private ChildOutput Respond(string call)
    {
        string? start = this
            .Answers.Keys.Where(key => call.StartsWith(value: key, comparisonType: StringComparison.Ordinal))
            .OrderByDescending(static key => key.Length)
            .FirstOrDefault();

        if (start is null)
        {
            return Output(status: 0, text: string.Empty);
        }

        Queue<ChildOutput> outputs = this.Answers[start];

        return outputs.Count > 1 ? outputs.Dequeue() : outputs.Peek();
    }

    // As $(...) keeps output: NULs dropped, the trailing newlines removed
    private static byte[] Kept(byte[] output)
    {
        byte[] text = [.. output.Where(static b => b != 0)];
        int end = text.Length;

        while (end > 0 && text[end - 1] == (byte)'\n')
        {
            --end;
        }

        return text[..end];
    }

    private static string How(ShellIo io)
    {
        char input = io.Input switch
        {
            ShellInput.Null => 'n',
            ShellInput.Bytes => 'b',
            ShellInput.Descriptor => 'd',
            _ => 'i',
        };
        char output = io.Output switch
        {
            ShellOutput.Null => 'n',
            ShellOutput.Capture => 'c',
            _ => 'i',
        };
        char errors = io.Errors switch
        {
            ShellErrors.Null => 'n',
            ShellErrors.Output => 'o',
            _ => 'i',
        };

        return string.Concat(input, output, errors) + (io.Asynchronous ? "&" : string.Empty);
    }

    private static string Join(IReadOnlyList<ReadOnlyMemory<byte>> arguments)
    {
        return string.Join(separator: ' ', values: arguments.Select(static a => Encoding.UTF8.GetString(a.Span)));
    }

    private static Dictionary<string, string> Commands()
    {
        Dictionary<string, string> found = new(StringComparer.Ordinal) { [TOOL] = TOOL };

        foreach (string name in (string[])["awk", "curl", "git", "grep", "jq", "sed", "sha256sum"])
        {
            found[name] = "/bin/" + name;
        }

        return found;
    }
}
