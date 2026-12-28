using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// A tick loop over fakes, with builders for the work list and run pr-path's answers
internal sealed class TickLoopRig
{
    public const string TOOL = "/s/bin/current/tool";

    public TickLoopRig()
    {
        this.Settings = new()
        {
            OrchestratorCmd = TOOL,
            Work = "/w",
            OrchestratorStateDir = "/s",
        };
        this.Loop = new(
            context: new(Settings: this.Settings, Run: this.Run, Owner: "acme", Variable: static _ => null),
            parts: new(
                Board: this.Board,
                Notices: this.Notices,
                Blocked: this.Blocked,
                Checks: this.Checks,
                Steps: this.Steps,
                Log: this.Log
            )
        );
    }

    public TickSettings Settings { get; }

    public TickRunState Run { get; } = new();

    public FakeTickLoopBoard Board { get; } = new();

    public FakeTickLoopNotices Notices { get; } = new();

    public FakeTickLoopBlocked Blocked { get; } = new();

    public FakeTickLoopChecks Checks { get; } = new();

    public FakeTickLoopSteps Steps { get; } = new();

    public FakeTickLoopLog Log { get; } = new();

    public TickLoop Loop { get; }

    public ValueTask<int> RunAsync(params IReadOnlyList<(string Id, string Type, string Repo, string Gate)> items)
    {
        return this.RunAsync(ignored: [], items: items);
    }

    public ValueTask<int> RunAsync(
        IReadOnlyList<string> ignored,
        IReadOnlyList<(string Id, string Type, string Repo, string Gate)> items
    )
    {
        TickWorkList list = new(
            ListJson: "[]",
            Count: items.Count,
            Ignored: ignored,
            ItemFields: [.. items.SelectMany(static item => new[] { item.Id, item.Type, item.Repo, "1" })],
            Gates: [.. items.Select(static item => item.Gate)]
        );

        return this.Loop.RunAsync(queue: list, cancellationToken: CancellationToken.None);
    }

    // A skip with the counter, the record's type, id and reason, whether the repository is marked as having active work
    // and the type of a Blocked notice to send (empty for none)
    public static IReadOnlyList<string> Skip(
        string counter,
        string type,
        string id,
        string reason,
        string mark,
        string blocked
    )
    {
        return ["pr-path", "skip", counter, type, id, reason, mark, "", blocked, "", "", "", "", "", "0"];
    }

    public static IReadOnlyList<string> NoPullRequest(string id)
    {
        return ["pr-path", "no-pr", "", "Issue", id, "", "0", "", "", "", "", "", "", "", "0"];
    }

    public static IReadOnlyList<string> Died(string type, string id, string reason)
    {
        return ["pr-path", "died", "", type, id, "", "0", reason, "", "", "", "", "", "", "0"];
    }

    // A work answer for the pull request (the pivot's when openPr is set) with the read's twenty fields, the state
    // first, and the path's records
    public static IReadOnlyList<string> Work(string type, string id, string openPr, string state)
    {
        IEnumerable<string> read = Enumerable
            .Range(0, 20)
            .Select(index =>
                index switch
                {
                    0 => state,
                    10 => "false",
                    _ => "",
                }
            );
        IEnumerable<string> records = Enumerable.Range(0, 19).Select(static index => index == 12 ? "0" : "");

        return ["pr-path", "work", "", type, id, "", "0", "", "", "", "", openPr, "", "", "20", .. read, .. records];
    }

    public static Func<IReadOnlyList<string>, IReadOnlyList<string>?> Answers(
        params IReadOnlyList<IReadOnlyList<string>?> answers
    )
    {
        Queue<IReadOnlyList<string>?> pending = new(answers);

        return _ => pending.Count == 0 ? null : pending.Dequeue();
    }
}
