using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// The Work block's reads and writes as a test sets them: each call recorded by name, each info and warn line kept. A git
// or state read is answered by its query's queued answers in turn (the last one standing), else by its standing answer
internal sealed class FakeWorkTools : IWorkTools
{
    public List<string> Calls { get; } = [];

    public List<string> Lines { get; } = [];

    public List<IReadOnlyList<string>> PromptRecords { get; } = [];

    public HashSet<string> Directories { get; } = [with(StringComparer.Ordinal)];

    public Dictionary<string, string> Files { get; } = [with(StringComparer.Ordinal)];

    public Dictionary<string, WorkGitAnswer?> Git { get; } = [with(StringComparer.Ordinal)];

    public Dictionary<string, Queue<WorkGitAnswer?>> GitQueue { get; } = [with(StringComparer.Ordinal)];

    public Dictionary<string, WorkStateAnswer?> State { get; } = [with(StringComparer.Ordinal)];

    public Dictionary<string, string?> Prompts { get; } = [with(StringComparer.Ordinal)];

    // The writes that fail, by the name each is recorded with
    public HashSet<string> Failing { get; } = [with(StringComparer.Ordinal)];

    public string? WriteDeath { get; set; }

    public bool ContainerFiles { get; set; } = true;

    public string? Incident { get; set; }

    public string? ClosingLabels { get; set; } = string.Empty;

    public string? Labels { get; set; } = string.Empty;

    public string? Heads { get; set; } = string.Empty;

    public IReadOnlyList<string> Held { get; set; } = [];

    public HashSet<string> Ancestors { get; } = [with(StringComparer.Ordinal)];

    public string? Queued { get; set; } = string.Empty;

    public string? OnHead { get; set; } = string.Empty;

    public string? OpenCount { get; set; } = "0";

    public HashSet<string> BlockedPullRequests { get; } = [with(StringComparer.Ordinal)];

    public bool BlockedUnknown { get; set; }

    public string? Json { get; set; } = "{}";

    public string? Comments { get; set; } = "[]";

    public string? Trusted { get; set; } = """["owner"]""";

    public string? Cut { get; set; }

    public string? Unaddressed { get; set; } = string.Empty;

    public WorkUnaddressedQuery? UnaddressedQuery { get; private set; }

    public void Info(string message)
    {
        this.Lines.Add("info: " + message);
    }

    public void Warn(string message)
    {
        this.Lines.Add("warn: " + message);
    }

    public DateTimeOffset Now()
    {
        return new(year: 2026, month: 1, day: 2, hour: 3, minute: 4, second: 5, offset: TimeSpan.Zero);
    }

    public bool IsDirectory(string path)
    {
        return this.Directories.Contains(path);
    }

    public bool IsFile(string path)
    {
        return this.Files.ContainsKey(path);
    }

    public bool Exists(string path)
    {
        return this.IsDirectory(path) || this.IsFile(path);
    }

    public string? ReadFile(string path)
    {
        return this.Files.GetValueOrDefault(path);
    }

    public void RemoveFile(string path)
    {
        this.Calls.Add("rm " + path);
        this.Files.Remove(path);
    }

    public string? WriteFile(string directory, string path, string content)
    {
        this.Calls.Add("write " + path);

        if (this.WriteDeath is not null)
        {
            return this.WriteDeath;
        }

        this.Files[path] = content;

        return null;
    }

    public bool TracksContainerFiles(WorkContext context)
    {
        return this.Record(name: "ls-files", answer: this.ContainerFiles);
    }

    public string? OpenIncident(WorkContext context, WorkIncidentQuery query)
    {
        return this.Record(name: "incident", answer: this.Incident);
    }

    public string? ClosingIssueLabels(WorkContext context)
    {
        return this.Record(name: "closing-labels", answer: this.ClosingLabels);
    }

    public string? LabelNames(WorkContext context, string pullRequestJson)
    {
        return this.Record(name: "label-names", answer: this.Labels);
    }

    public void AddLabel(WorkContext context, string label)
    {
        this.Calls.Add("add-label " + label);
    }

    public bool ResetOriginRemote(WorkContext context)
    {
        return this.Write("reset-origin");
    }

    public bool FetchPrune(WorkContext context)
    {
        return this.Write("fetch-prune");
    }

    public bool CheckoutBranch(WorkContext context, string directory, string branch, bool quiet)
    {
        return this.Write("checkout " + directory + " " + branch);
    }

    public bool RebaseOntoOriginMain(WorkContext context)
    {
        return this.Write("rebase");
    }

    public bool Clone(WorkContext context, string url, string directory)
    {
        return this.Write("clone " + url + " " + directory);
    }

    public bool CheckoutTrackingBranch(WorkContext context, string branch)
    {
        return this.Write("checkout-tracking " + branch);
    }

    public bool PullFastForward(WorkContext context, string directory)
    {
        return this.Write("pull " + directory);
    }

    public bool StashPush(WorkContext context, string message)
    {
        return this.Write("stash-push " + message);
    }

    public bool DropStash(WorkContext context, string reference)
    {
        return this.Write("stash-drop " + reference);
    }

    public bool PushWithLease(WorkContext context)
    {
        return this.Write("push");
    }

    public WorkGitAnswer? GitRead(WorkContext context, IReadOnlyList<string> arguments, bool quiet)
    {
        string query = arguments[0];
        this.Calls.Add("git " + query);

        if (this.GitQueue.TryGetValue(key: query, value: out Queue<WorkGitAnswer?>? queue) && queue.Count > 0)
        {
            return queue.Count == 1 ? queue.Peek() : queue.Dequeue();
        }

        return this.Git.GetValueOrDefault(query);
    }

    public string? RemoteHeads(WorkContext context, string branch)
    {
        return this.Record(name: "ls-remote " + branch, answer: this.Heads);
    }

    public bool FetchBranch(WorkContext context, string branch)
    {
        return this.Write("fetch-branch " + branch);
    }

    public IReadOnlyList<string> HeldCommits(WorkContext context, string branch)
    {
        return this.Record(name: "held " + branch, answer: this.Held);
    }

    public bool IsAncestor(WorkContext context, string ancestor, string commit)
    {
        return this.Ancestors.Contains(ancestor + " " + commit);
    }

    public string? QueuedItems(WorkContext context, string itemsJson)
    {
        return this.Record(name: "queued", answer: this.Queued);
    }

    public string? OpenPullRequestsOnHead(WorkContext context, string branch)
    {
        return this.Record(name: "on-head " + branch, answer: this.OnHead);
    }

    public string? OpenPullRequestCount(WorkContext context, string branch)
    {
        return this.Record(name: "open-count " + branch, answer: this.OpenCount);
    }

    public ValueTask<bool?> PullRequestBlockedAsync(
        WorkContext context,
        string number,
        WorkRetry retry,
        CancellationToken cancellationToken
    )
    {
        bool? blocked = this.BlockedUnknown ? null : this.BlockedPullRequests.Contains(number);

        return ValueTask.FromResult(this.Record(name: "blocked " + number, answer: blocked));
    }

    public ValueTask<string?> PullRequestJsonAsync(
        WorkContext context,
        WorkRetry retry,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(this.Record(name: "pr-json", answer: this.Json));
    }

    public ValueTask<string?> ReviewCommentsAsync(
        WorkContext context,
        WorkRetry retry,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(this.Record(name: "review-comments", answer: this.Comments));
    }

    public string? TrustedLogins(WorkContext context, WorkTrustedQuery query)
    {
        return this.Record(name: "trusted", answer: this.Trusted);
    }

    public WorkStateAnswer? StateRead(WorkContext context, string query, IReadOnlyList<string> arguments)
    {
        this.Calls.Add("state " + query + " " + string.Join(separator: ' ', values: arguments));

        return this.State.GetValueOrDefault(query);
    }

    public bool StateWrite(WorkContext context, string command, IReadOnlyList<string> arguments)
    {
        return this.Write(command + " " + string.Join(separator: ' ', values: arguments));
    }

    public string? Truncate(WorkContext context, string text)
    {
        return this.Record(name: "truncate", answer: this.Cut);
    }

    public string? UnaddressedComments(WorkContext context, WorkUnaddressedQuery query)
    {
        this.UnaddressedQuery = query;

        return this.Record(name: "unaddressed", answer: this.Unaddressed);
    }

    public string? Prompt(WorkContext context, string kind, IReadOnlyList<string> records)
    {
        this.PromptRecords.Add(records);

        return this.Record(
            name: "prompt " + kind,
            answer: this.Prompts.TryGetValue(key: kind, value: out string? text) ? text : "text of " + kind
        );
    }

    private bool Write(string name)
    {
        this.Calls.Add(name);

        return !this.Failing.Contains(name);
    }

    private T Record<T>(string name, T answer)
    {
        this.Calls.Add(name);

        return answer;
    }
}
