using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Each step answers through the function a test sets (no answer when unset) and records the step it was asked for
internal sealed class FakeTickLoopSteps : ITickSteps
{
    public Func<IReadOnlyList<string>, IReadOnlyList<string>?> PullRequestPath { get; set; } = static _ => null;

    public Func<IReadOnlyList<string>, IReadOnlyList<string>?> IssuePath { get; set; } = static _ => null;

    public Func<string, IReadOnlyList<string>, IReadOnlyList<string>?> WorkStep { get; set; } = static (_, _) => null;

    public Func<IReadOnlyList<string>, IReadOnlyList<string>?> SessionRun { get; set; } = static _ => null;

    public string Login { get; set; } = "steward";

    // The tool's exit status for remove-secrets
    public int SecretsRemovalStatus { get; set; }

    public List<string> Calls { get; } = [];

    public ValueTask<IReadOnlyList<string>?> PullRequestPathAnswerAsync(
        IReadOnlyList<string> request,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("pr-path " + request[0] + " " + request[1]);

        return ValueTask.FromResult(this.PullRequestPath(request));
    }

    public ValueTask<IReadOnlyList<string>?> IssuePathAnswerAsync(
        IReadOnlyList<string> request,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("issue-path");

        return ValueTask.FromResult(this.IssuePath(request));
    }

    public ValueTask<IReadOnlyList<string>?> WorkStepAnswerAsync(
        string step,
        IReadOnlyList<string> records,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add(step);

        return ValueTask.FromResult(this.WorkStep(arg1: step, arg2: records));
    }

    public ValueTask<IReadOnlyList<string>?> SessionRunAnswerAsync(
        IReadOnlyList<string> records,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("session");

        return ValueTask.FromResult(this.SessionRun(records));
    }

    public string OriginMain(string checkout)
    {
        return "";
    }

    public string? LowestClosingIssue(string command, string pullRequestJson, string repository)
    {
        return null;
    }

    public TickLinkOutcome LinkPivotDirectory(
        string command,
        string issueDirectory,
        string pullRequestDirectory,
        string activity
    )
    {
        this.Calls.Add("link " + issueDirectory + " " + pullRequestDirectory);

        return new(Status: 0, Words: []);
    }

    public TickOwnerToken OwnerToken(string configDirectory, string owner)
    {
        return new(Token: "", File: "", Problem: "");
    }

    public int RemoveSecrets(string command, string container)
    {
        this.Calls.Add("remove-secrets " + container);

        return this.SecretsRemovalStatus;
    }

    public ValueTask<string> ResolveLoginAsync(CancellationToken cancellationToken)
    {
        this.Calls.Add("resolve-login");

        return ValueTask.FromResult(this.Login);
    }
}
