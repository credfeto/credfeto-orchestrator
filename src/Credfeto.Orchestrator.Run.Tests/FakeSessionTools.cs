using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Session's tools as a test sets them (slice 127 of 128 of #252): every call recorded as its words joined by spaces,
// the tool's answers looked up by the longest set prefix of those words, a small in-memory file system for the
// temporary files and the reads, and the container run as the test scripts it. No process is ever started
internal sealed class FakeSessionTools : ISessionTools
{
    private readonly Dictionary<string, SessionOutput> _answers = new(StringComparer.Ordinal)
    {
        ["prompt check-length"] = SessionOutput.Of(status: 0, output: "12\n"),
        ["podman container-exists"] = SessionOutput.Of(status: 1, output: string.Empty),
        ["podman pull-duration-baseline"] = SessionOutput.Of(status: 1, output: string.Empty),
        ["podman denials-summary"] = SessionOutput.Of(status: 0, output: string.Empty),
        ["podman result-text"] = SessionOutput.Of(status: 0, output: "All done\n"),
        ["podman result-is-error"] = SessionOutput.Of(status: 0, output: "false\n"),
        ["podman result-object-check"] = SessionOutput.Of(status: 0, output: "true\n"),
        ["podman result-type-check"] = SessionOutput.Of(status: 0, output: "true\n"),
        ["podman background-stall"] = SessionOutput.Of(status: 1, output: string.Empty),
        ["podman diagnostic-refusal"] = SessionOutput.Of(status: 1, output: string.Empty),
        ["podman tool-denied-quit"] = SessionOutput.Of(status: 1, output: string.Empty),
        ["podman clean-review"] = SessionOutput.Of(status: 1, output: string.Empty),
        ["state infra-failures"] = SessionOutput.Of(status: 0, output: "0"),
        ["state session-outcome"] = SessionOutput.Of(status: 0, output: "ok\n"),
        ["predicate pr-has-pending-ci-checks"] = SessionOutput.Of(status: 3, output: string.Empty),
        ["checks session-progress-reason"] = SessionOutput.Of(status: 1, output: string.Empty),
    };

    private readonly Dictionary<string, int> _statuses = [with(StringComparer.Ordinal)];

    private readonly Dictionary<string, byte[]> _files = [with(StringComparer.Ordinal)];

    private int _temporary;

    public FakeSessionTools()
    {
        this._files["/secrets/secret-files"] = Encoding.UTF8.GetBytes(".env\n*.pem\n");
    }

    public List<string> Calls { get; } = [];

    public List<string> Lines { get; } = [];

    // Each tool call's stdin, by the index of its call
    public Dictionary<int, string> Inputs { get; } = [];

    // Each secret created: its name and the value piped to podman
    public List<(string Name, string Secret)> Created { get; } = [];

    // The podman run's arguments as the container got them
    public List<string> RunArguments { get; } = [];

    public HashSet<string> Directories { get; } = [with(StringComparer.Ordinal)];

    public HashSet<string> Sockets { get; } = [with(StringComparer.Ordinal)];

    public HashSet<string> Absent { get; } = [with(StringComparer.Ordinal), "/secrets-local/secret-files.local"];

    public List<string> RepositoryFiles { get; } = [];

    // The container's run: the status the tool's timeout gave, what it wrote as the result and on stderr; null for a
    // tool that stopped before it started the container
    public int? ContainerStatus { get; set; } = 0;

    public string Result { get; set; } = "{\"type\":\"result\"}";

    public string ContainerErrors { get; set; } = string.Empty;

    public bool Started { get; private set; }

    public SessionOutput GitHubAnswer { get; set; } = SessionOutput.Of(status: 0, output: "{}");

    public void Answer(string words, int status, string output)
    {
        this._answers[words] = SessionOutput.Of(status: status, output: output);
    }

    public void Status(string words, int status)
    {
        this._statuses[words] = status;
    }

    public void SetFile(string path, string content)
    {
        this._files[path] = Encoding.UTF8.GetBytes(content);
    }

    public bool HasFile(string path)
    {
        return this._files.ContainsKey(path) || this.Directories.Contains(path);
    }

    public IEnumerable<string> Temporaries()
    {
        return this
            ._files.Keys.Concat(this.Directories)
            .Where(path =>
                path.StartsWith(value: "/run/user/tmp.", comparisonType: StringComparison.Ordinal)
                || path.StartsWith(value: "/tmp/tmp.", comparisonType: StringComparison.Ordinal)
            );
    }

    public int Count(string words)
    {
        return this.Calls.Count(call => Starts(call: call, words: words));
    }

    public void Info(string message)
    {
        this.Lines.Add("info: " + message);
    }

    public void Warn(string message)
    {
        this.Lines.Add("warn: " + message);
    }

    public void Success(string message)
    {
        this.Lines.Add("success: " + message);
    }

    public void Note(string message)
    {
        this.Lines.Add("note: " + message);
    }

    public void Output(ReadOnlySpan<byte> text)
    {
        this.Lines.Add("stdout: " + Encoding.UTF8.GetString(text));
    }

    public void Error(ReadOnlySpan<byte> text)
    {
        if (!text.IsEmpty)
        {
            this.Lines.Add("stderr: " + Encoding.UTF8.GetString(text));
        }
    }

    public SessionOutput Tool(SessionRequest request, IReadOnlyList<string> arguments, string? input, bool quiet)
    {
        string call = this.Record(arguments: arguments, input: input);

        return this.Lookup(call);
    }

    public int ToolRun(SessionRequest request, IReadOnlyList<string> arguments, bool toErrors)
    {
        string call = this.Record(arguments: arguments, input: null);

        return this.StatusOf(call);
    }

    public int ToolRunWithInput(SessionRequest request, IReadOnlyList<string> arguments, string input)
    {
        string call = this.Record(arguments: arguments, input: input);

        return this.StatusOf(call);
    }

    public int CreateSecret(SessionRequest request, string name, string secret)
    {
        string call = this.Record(arguments: ["podman", "create-secret", "--name", name], input: null);
        this.Created.Add((name, secret));

        return this.StatusOf(call);
    }

    public int RunContainer(
        SessionRequest request,
        IReadOnlyList<string> toolArguments,
        IReadOnlyList<string> podmanArguments,
        string outputFile,
        string errorFile
    )
    {
        _ = this.Record(arguments: ["podman", "run-container", .. toolArguments], input: null);
        this.RunArguments.AddRange(podmanArguments);
        this._files[errorFile] = Encoding.UTF8.GetBytes(this.ContainerErrors);

        if (this.ContainerStatus is null)
        {
            return 125;
        }

        string statusFile = toolArguments[^1];
        string exit = this.ContainerStatus.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        this._files[statusFile] = Encoding.UTF8.GetBytes("started\n" + exit + "\n");
        this._files[outputFile] = Encoding.UTF8.GetBytes(this.Result);

        return 0;
    }

    public SessionOutput GitHub(IReadOnlyList<string> arguments, string? input)
    {
        string call = this.Record(arguments: ["gh", .. arguments], input: input);

        return this._answers.ContainsKey(call) || this.Longest(call) is not null
            ? this.Lookup(call)
            : this.GitHubAnswer;
    }

    public SessionOutput Program(string name, IReadOnlyList<string> arguments, string? input)
    {
        string call = this.Record(arguments: [name, .. arguments], input: input);

        return this.Lookup(call);
    }

    public int CopyPublicKey(string key, string gnupgHome)
    {
        return this.StatusOf(this.Record(arguments: ["copy-public-key", key, gnupgHome], input: null));
    }

    public DateTimeOffset Now()
    {
        return new(year: 2026, month: 12, day: 27, hour: 10, minute: 30, second: 5, offset: TimeSpan.Zero);
    }

    public ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        _ = this.Record(arguments: ["pause"], input: null);

        return ValueTask.CompletedTask;
    }

    public void MarkStarted()
    {
        this.Started = true;
    }

    public string? TemporaryFile(string directory, string suffix)
    {
        string path = this.NextTemporary(directory: directory, suffix: suffix);
        this._files[path] = [];

        return path;
    }

    public string? TemporaryDirectory(string directory, string suffix)
    {
        string path = this.NextTemporary(directory: directory, suffix: suffix);
        this.Directories.Add(path);

        return path;
    }

    public bool WriteFile(string path, ReadOnlySpan<byte> content)
    {
        this._files[path] = content.ToArray();

        return true;
    }

    public byte[]? ReadFile(string path)
    {
        return this._files.GetValueOrDefault(path);
    }

    public bool CopyFile(string source, string destination)
    {
        if (!this._files.TryGetValue(key: source, value: out byte[]? content))
        {
            return false;
        }

        this._files[destination] = content;

        return true;
    }

    public bool MakeDirectories(string path)
    {
        this.Directories.Add(path);

        return true;
    }

    public bool OwnerOnly(string path)
    {
        return true;
    }

    public bool Touch(string path)
    {
        return true;
    }

    public bool Delete(string path)
    {
        _ = this._files.Remove(path);

        return true;
    }

    public bool DeleteTree(string path)
    {
        _ = this.Directories.Remove(path);

        return true;
    }

    public SessionPathKind Kind(string path, bool follow)
    {
        if (this.Sockets.Contains(path))
        {
            return SessionPathKind.Socket;
        }

        if (this.Directories.Contains(path))
        {
            return SessionPathKind.Directory;
        }

        if (this._files.ContainsKey(path))
        {
            return SessionPathKind.File;
        }

        // Any other path a mount names is taken for a directory that is there, unless a test says it is missing
        return this.Absent.Contains(path) ? SessionPathKind.Missing : SessionPathKind.Directory;
    }

    public IReadOnlyList<string>? Entries(string directory)
    {
        return [];
    }

    public IReadOnlyList<string> Files(string directory)
    {
        return this.RepositoryFiles;
    }

    public bool? Idle(string directory, int minutes, bool directoryTimeCounts)
    {
        return false;
    }

    private static bool Starts(string call, string words)
    {
        return StringComparer.Ordinal.Equals(x: call, y: words)
            || call.StartsWith(value: words + " ", comparisonType: StringComparison.Ordinal);
    }

    private string Record(IReadOnlyList<string> arguments, string? input)
    {
        string call = string.Join(separator: ' ', values: arguments);
        this.Calls.Add(call);

        if (input is not null)
        {
            this.Inputs[this.Calls.Count - 1] = input;
        }

        return call;
    }

    private string? Longest(string call)
    {
        return this
            ._answers.Keys.Concat(this._statuses.Keys)
            .Where(words => Starts(call: call, words: words))
            .OrderByDescending(words => words.Length)
            .FirstOrDefault();
    }

    private SessionOutput Lookup(string call)
    {
        string? words = this.Longest(call);

        if (words is null)
        {
            return SessionOutput.Of(status: 0, output: string.Empty);
        }

        return this._answers.TryGetValue(key: words, value: out SessionOutput? output)
            ? output
            : SessionOutput.Of(status: this._statuses[words], output: string.Empty);
    }

    private int StatusOf(string call)
    {
        string? words = this.Longest(call);

        if (words is null)
        {
            return 0;
        }

        return this._statuses.TryGetValue(key: words, value: out int status) ? status : this._answers[words].Status;
    }

    private string NextTemporary(string directory, string suffix)
    {
        ++this._temporary;
        string root = directory.Length > 0 ? directory : "/tmp";

        return root + "/tmp." + this._temporary.ToString(System.Globalization.CultureInfo.InvariantCulture) + suffix;
    }
}
