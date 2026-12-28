using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run.Tests;

// TickWorkflowBoard's tools as a test sets them (slice 128 of 128 of #252): each gh call recorded as its words joined
// by spaces and answered by the first registered fragment it holds (an answer list is taken in turn, its last one
// repeated), the tool's reads answered by prefix, the project cache per repository, an in-memory file system, a set
// clock and the webhook posts recorded. No process is ever started
internal sealed class FakeTickBoardTools : ITickBoardTools
{
    private readonly List<(string Fragment, Queue<SessionOutput> Answers)> _github = [];

    private readonly Dictionary<string, SessionOutput> _tool = [with(StringComparer.Ordinal)];

    public List<string> Calls { get; } = [];

    public List<string?> Inputs { get; } = [];

    public List<string> ToolCalls { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<string> Infos { get; } = [];

    public Dictionary<string, string> Files { get; } = [with(StringComparer.Ordinal)];

    public Dictionary<string, StateResult> Caches { get; } = [with(StringComparer.Ordinal)];

    public int CacheLoads { get; private set; }

    public long Clock { get; set; } = 1_800_000_000;

    public List<(string Url, string Payload)> Posts { get; } = [];

    public void OnGitHub(string fragment, params SessionOutput[] answers)
    {
        this._github.Add((fragment, new(answers)));
    }

    public void OnTool(string words, int status, string output)
    {
        this._tool[words] = SessionOutput.Of(status: status, output: output);
    }

    public void Info(string message)
    {
        this.Infos.Add(message);
    }

    public void Warn(string message)
    {
        this.Warnings.Add(message);
    }

    public long Now()
    {
        return this.Clock;
    }

    public SessionOutput GitHub(IReadOnlyList<string> arguments, string? input)
    {
        string words = string.Join(separator: ' ', values: arguments);
        this.Calls.Add(words);
        this.Inputs.Add(input);

        foreach ((string fragment, Queue<SessionOutput> answers) in this._github)
        {
            if (words.Contains(value: fragment, comparisonType: StringComparison.Ordinal))
            {
                return answers.Count > 1 ? answers.Dequeue() : answers.Peek();
            }
        }

        return SessionOutput.Of(status: 1, output: string.Empty) with
        {
            Errors = "no answer set\n",
        };
    }

    public SessionOutput Tool(IReadOnlyList<string> arguments)
    {
        string words = string.Join(separator: ' ', values: arguments);
        this.ToolCalls.Add(words);
        string? key = this
            ._tool.Keys.Where(prefix => words.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal))
            .OrderByDescending(static prefix => prefix.Length)
            .FirstOrDefault();

        return key is null ? SessionOutput.Of(status: 1, output: string.Empty) : this._tool[key];
    }

    public ValueTask<StateResult> LoadProjectCacheAsync(
        string sessionDirectory,
        string repository,
        string cacheVersion,
        long ttl,
        long now,
        CancellationToken cancellationToken
    )
    {
        ++this.CacheLoads;

        return ValueTask.FromResult(
            this.Caches.TryGetValue(key: repository, value: out StateResult cached)
                ? cached
                : new StateResult(Output: ReadOnlyMemory<byte>.Empty, ExitCode: 1)
        );
    }

    public string? ReadFile(string path)
    {
        return this.Files.GetValueOrDefault(path);
    }

    public bool WriteFile(string directory, string path, string content)
    {
        this.Files[path] = content;

        return true;
    }

    public void RemoveFile(string path)
    {
        _ = this.Files.Remove(path);
    }

    public ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        return ValueTask.CompletedTask;
    }

    public int PostWebhook(string url, string payload)
    {
        this.Posts.Add((url, payload));

        return 0;
    }

    // A project-cache hit for the board P1 with the ten states as o0 to o9
    public static StateResult CacheHit()
    {
        StringBuilder answer = new("\nP1\nF1\n");

        for (int index = 0; index < TickBoards.States.Count; ++index)
        {
            answer.Append(TickBoards.States[index]).Append('\n').Append(TickBoards.OptionId(index)).Append('\n');
        }

        return new(Output: Encoding.UTF8.GetBytes(answer.ToString()), ExitCode: 0);
    }
}
