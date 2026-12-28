using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// ITickTools for the tick tests: each command run is recorded as one line ("tool <args>", "gh <args>", "git <args>"),
// answered by the last answer registered for a prefix of it (status 0 and no output otherwise); files live in a
// dictionary; posts are recorded as "<url> <payload>" and fail for the URLs in FailingUrls
internal sealed class FakeTickTools : ITickTools
{
    private readonly List<(string Prefix, TickToolOutput Answer)> _answers = [];

    private readonly List<(string Prefix, TickToolOutput Answer)> _onceAnswers = [];

    public long Clock { get; set; } = 1_766_000_000;

    public Dictionary<string, string> Variables { get; } = [with(StringComparer.Ordinal)];

    public Dictionary<string, string> FileTexts { get; } = [with(StringComparer.Ordinal)];

    public HashSet<string> Directories { get; } = [with(StringComparer.Ordinal)];

    public HashSet<string> FailingUrls { get; } = [with(StringComparer.Ordinal)];

    // Paths [ -e ] does not find (every other path exists) and paths that are sockets
    public HashSet<string> MissingPaths { get; } = [with(StringComparer.Ordinal)];

    public HashSet<string> Sockets { get; } = [with(StringComparer.Ordinal)];

    public List<string> Calls { get; } = [];

    public List<string> Posts { get; } = [];

    public List<string> Lines { get; } = [];

    public List<string> TreeFiles { get; } = [];

    // What the container run writes to its log, and its timeout status ("started" alone when null)
    public string RunLog { get; set; } = string.Empty;

    public int? RunStatus { get; set; }

    public string LastInput { get; private set; } = string.Empty;

    // What the last container run was handed on stdin
    public string RunInput { get; private set; } = string.Empty;

    public void Answer(string prefix, int status, string output = "")
    {
        this._answers.Add((prefix, new(Status: status, Output: output)));
    }

    // An answer given once, to the first command it is a prefix of, before any answer Answer registered
    public void AnswerOnce(string prefix, int status, string output = "")
    {
        this._onceAnswers.Add((prefix, new(Status: status, Output: output)));
    }

    public long Now()
    {
        return this.Clock;
    }

    public string? Variable(string name)
    {
        return this.Variables.TryGetValue(key: name, value: out string? value) ? value : null;
    }

    public ValueTask InfoAsync(string message, CancellationToken cancellationToken)
    {
        this.Lines.Add("info " + message);

        return ValueTask.CompletedTask;
    }

    public ValueTask WarnAsync(string message, CancellationToken cancellationToken)
    {
        this.Lines.Add("warn " + message);

        return ValueTask.CompletedTask;
    }

    public ValueTask DieTextAsync(string message, CancellationToken cancellationToken)
    {
        this.Lines.Add("die " + message);

        return ValueTask.CompletedTask;
    }

    public ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        this.Calls.Add("sleep " + seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));

        return ValueTask.CompletedTask;
    }

    public ValueTask<TickToolOutput> ToolAsync(TickToolCall call, CancellationToken cancellationToken)
    {
        this.LastInput = call.Input ?? string.Empty;
        string mcp = call.WithMcp ? "mcp " : string.Empty;

        return ValueTask.FromResult(this.Run(mcp + "tool " + string.Join(separator: ' ', values: call.Arguments)));
    }

    public ValueTask<int> ToolToFileAsync(
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> input,
        string outputPath,
        CancellationToken cancellationToken
    )
    {
        this.RunInput = Encoding.UTF8.GetString(input.Span);
        TickToolOutput answer = this.Run("tool " + string.Join(separator: ' ', values: arguments));
        this.FileTexts[outputPath] = this.RunLog;
        int statusAt = arguments.ToList().IndexOf("--status-file");
        string started = this.RunStatus is { } status
            ? "started\n" + status.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n"
            : "started\n";

        if (statusAt >= 0 && answer.Status == 0)
        {
            this.FileTexts[arguments[statusAt + 1]] = started;
        }

        return ValueTask.FromResult(answer.Status);
    }

    public ValueTask<TickToolOutput> CommandAsync(
        string program,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(this.Run(program + " " + string.Join(separator: ' ', values: arguments)));
    }

    public ValueTask<bool> PostAsync(string payload, string url, CancellationToken cancellationToken)
    {
        this.Posts.Add(url + " " + payload);

        return ValueTask.FromResult(!this.FailingUrls.Contains(url));
    }

    public bool IsFile(string path)
    {
        return this.FileTexts.ContainsKey(path);
    }

    public bool IsDirectory(string path)
    {
        return this.Directories.Contains(path);
    }

    public bool IsSocket(string path)
    {
        return this.Sockets.Contains(path);
    }

    public bool Exists(string path)
    {
        return !this.MissingPaths.Contains(path);
    }

    public IReadOnlyList<string>? Files(string root)
    {
        return this.TreeFiles;
    }

    public bool DeleteTree(string path)
    {
        return this.Delete(path + "/.keep");
    }

    public string? ReadText(string path)
    {
        return this.FileTexts.TryGetValue(key: path, value: out string? text) ? text : null;
    }

    public bool WriteText(string path, string content)
    {
        this.FileTexts[path] = content;

        return true;
    }

    public bool Delete(string path)
    {
        _ = this.FileTexts.Remove(path);

        return true;
    }

    public bool Move(string source, string destination)
    {
        if (!this.FileTexts.Remove(key: source, value: out string? text))
        {
            return false;
        }

        this.FileTexts[destination] = text;

        return true;
    }

    private TickToolOutput Run(string line)
    {
        this.Calls.Add(line);

        int once = this._onceAnswers.FindIndex(answer =>
            line.StartsWith(value: answer.Prefix, comparisonType: StringComparison.Ordinal)
        );

        if (once >= 0)
        {
            TickToolOutput answer = this._onceAnswers[once].Answer;
            this._onceAnswers.RemoveAt(once);

            return answer;
        }

        for (int i = this._answers.Count - 1; i >= 0; --i)
        {
            if (line.StartsWith(value: this._answers[i].Prefix, comparisonType: StringComparison.Ordinal))
            {
                return this._answers[i].Answer;
            }
        }

        return new(Status: 0, Output: string.Empty);
    }
}
