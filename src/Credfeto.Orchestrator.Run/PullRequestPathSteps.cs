using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// PullRequestPath's pull-request steps (slice 127 of 128 of #252): the run's components, each given the request oneshot
// sent, this process's environment (the one oneshot exported to it, PATH and HOME as it holds them) and this process as
// the "child" whose working directory, standard files and settings the commands are compared with, so they run as
// oneshot's own commands would; the signal mask bash's children had is the one this process started with, none
[SupportedOSPlatform("linux")]
public sealed partial class PullRequestPathSteps : IPullRequestPathSteps
{
    private static readonly int Child = Environment.ProcessId;

    private readonly TimeProvider _time;
    private readonly IssuePathTools _issueTools;
    private readonly PullRequestRead _read;
    private readonly PullRequestRest _rest;
    private readonly PullRequestBlocked _blocked;
    private readonly PullRequestBlocked _issueBlocked;
    private readonly PullRequestBlockedNotice _notice = new(new PullRequestBlockedNoticeTools(blockedSignals: 0));
    private readonly PullRequestBlockedSide _side = new(new PullRequestBlockedSideTools(blockedSignals: 0));
    private readonly PullRequestStandOff _standOff = new(new PullRequestStandOffTools(blockedSignals: 0));
    private readonly IReadOnlyList<ReadOnlyMemory<byte>> _environment = ProcessEnvironment.ReadOwn();

    public PullRequestPathSteps(TimeProvider time)
    {
        this._time = time;
        this._issueTools = new(time);
        this._blocked = new(new PullRequestBlockedTools(blockedSignals: 0));
        this._issueBlocked = PullRequestBlocked.ForIssue(new PullRequestBlockedTools(blockedSignals: 0));
        this._read = new(new PullRequestReadTools(blockedSignals: 0, time: time));
        this._rest = new(new PullRequestRestTools(blockedSignals: 0, time: time));
    }

    public void Info(string message)
    {
        byte[] line = BashLog.InfoLine(
            message: Encoding.UTF8.GetBytes(message),
            terminal: Terminal.Is(Terminal.OUTPUT)
        );
        _ = PullRequestReadTools.WriteAll(descriptor: Terminal.OUTPUT, bytes: line);
    }

    public void Warn(string message)
    {
        byte[] line = BashLog.WarnLine(message: Encoding.UTF8.GetBytes(message), terminal: Terminal.Is(Terminal.ERROR));
        _ = PullRequestReadTools.WriteAll(descriptor: Terminal.ERROR, bytes: line);
    }

    public async ValueTask<PullRequestPathRead> ReadAsync(
        PullRequestPathRequest request,
        ReadOnlyMemory<byte> login,
        CancellationToken cancellationToken
    )
    {
        PullRequestReadRequest read = new(
            Index: 0,
            Number: request.Number,
            Repository: request.RepositoryFull,
            Login: login,
            Attempts: request.FetchAttempts,
            Delay: request.FetchDelay,
            Command: request.Command,
            McpUrl: request.McpUrl,
            Path: this.Variable("PATH"),
            Home: this.Variable("HOME"),
            Environment: this._environment
        );
        IReadOnlyList<byte[]> answer = PullRequestRead.Records(
            await this._read.ReadAsync(request: read, child: Child, cancellationToken: cancellationToken)
        );
        string verdict = Field(answer: answer, index: 1);

        if (StringComparer.Ordinal.Equals(x: verdict, y: PullRequestRead.FieldsFailed))
        {
            this.WarnFields(request: request, login: login, reason: Field(answer: answer, index: 2));
        }

        return new(Verdict: verdict, Open: this._read.LastOpen);
    }

    public string Blocked(PullRequestPathRequest request, PullRequestOpenRead read)
    {
        return Verdict(this._blocked.Take(request: this.BlockedRequest(request), blocked: read.Blocked, child: Child));
    }

    public string IssueBlocked(PullRequestPathRequest request, bool blocked)
    {
        return Verdict(this._issueBlocked.Take(request: this.BlockedRequest(request), blocked: blocked, child: Child));
    }

    public string BlockedSide(PullRequestPathRequest request, PullRequestOpenRead read)
    {
        PullRequestBlockedSideRequest side = new(
            Index: 0,
            Number: request.Number,
            Repository: request.Repository,
            SessionDirectory: request.SessionDirectory,
            Command: request.Command,
            Image: request.Image,
            MaxEnvUnblocks: request.MaxEnvUnblocks,
            MaxTotal: request.MaxPullRequestTotal,
            MaxIdle: request.MaxPullRequestIdle,
            Path: this.Variable("PATH"),
            Home: this.Variable("HOME"),
            Environment: this._environment
        );

        return Verdict(this._side.Take(request: side, json: read.Json, child: Child));
    }

    public string BlockedNotice(PullRequestPathRequest request)
    {
        byte[] key = Key(request);
        PullRequestBlockedNoticeRequest notice = new(
            Index: 0,
            Number: request.Number,
            Repository: request.Repository,
            RepositoryFull: request.RepositoryFull,
            SessionDirectory: request.SessionDirectory,
            Command: request.Command,
            Webhooks: request.BlockedWebhooks,
            ProjectId: request.ProjectId,
            Fetched: request.Fetched,
            CachedOption: PullRequestPathRequest.Cached(map: request.CachedOptionIds.Span, key: key),
            CachedPresence: PullRequestPathRequest.Cached(map: request.CachedPresences.Span, key: key),
            OptionCount: request.OptionCount,
            Options: request.Options,
            Path: this.Variable("PATH"),
            Home: this.Variable("HOME"),
            Environment: this._environment
        );

        return Verdict(this._notice.Take(request: notice, child: Child));
    }

    public (string Verdict, byte[] Logins) StandOff(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> login
    )
    {
        byte[] answer = this._standOff.Take(
            request: this.StandOffRequest(request: request, login: login),
            json: read.Json,
            child: Child,
            cached: request.CachedTrustedLogins
        );
        IReadOnlyList<byte[]> fields = PullRequestRead.Records(answer);

        return (Field(answer: fields, index: 1), fields.Count > 2 ? fields[2] : []);
    }

    public (byte[]? Logins, bool Refused) TrustedLogins(PullRequestPathRequest request)
    {
        return this._standOff.TrustedLoginsOnly(
            request: this.StandOffRequest(request: request, login: request.Login),
            child: Child,
            cached: request.CachedTrustedLogins
        );
    }

    private PullRequestBlockedRequest BlockedRequest(PullRequestPathRequest request)
    {
        return new(
            Index: 0,
            Number: request.Number,
            Repository: request.Repository,
            SessionDirectory: request.SessionDirectory,
            Command: request.Command,
            Path: this.Variable("PATH"),
            Home: this.Variable("HOME"),
            Environment: this._environment
        );
    }

    private PullRequestStandOffRequest StandOffRequest(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
    {
        return new(
            Index: 0,
            Number: request.Number,
            Repository: request.Repository,
            RepositoryFull: request.RepositoryFull,
            Owner: request.Owner,
            Command: request.Command,
            McpUrl: request.McpUrl,
            Whitelist: request.Whitelist,
            Apps: request.Apps,
            Creator: request.Creator,
            Attempts: request.CollaboratorAttempts,
            Delay: request.CollaboratorDelay,
            Login: login,
            Path: this.Variable("PATH"),
            Home: this.Variable("HOME"),
            Environment: this._environment
        );
    }

    // read_pr_fields' warning for the reason the read gave (none for mktemp)
    private void WarnFields(PullRequestPathRequest request, ReadOnlyMemory<byte> login, string reason)
    {
        string command = Encoding.UTF8.GetString(request.Command.Span);
        string read = command + (login.IsEmpty ? " discovery pr-fields" : " discovery pr-fields-for");
        string expected = login.IsEmpty ? "20" : "21";

        if (reason.StartsWith(value: "exit:", comparisonType: StringComparison.Ordinal))
        {
            this.Warn(read + " failed (exit " + reason[5..] + "): cannot read the pull request's fields");
        }
        else if (reason.StartsWith(value: "count:", comparisonType: StringComparison.Ordinal))
        {
            this.Warn(
                read
                    + " printed "
                    + reason[6..]
                    + " field(s), not "
                    + expected
                    + ": cannot read the pull request's fields"
            );
        }
        else if (StringComparer.Ordinal.Equals(x: reason, y: "blocked"))
        {
            this.Warn(
                read + " cannot tell whether the pull request carries Blocked (a label name only grep can judge)"
            );
        }
    }

    // A variable of this process's environment as bash held it, null when it is not set
    private ReadOnlyMemory<byte>? Variable(string name)
    {
        byte[] prefix = Encoding.ASCII.GetBytes(name + "=");

        foreach (ReadOnlyMemory<byte> entry in this._environment)
        {
            if (entry.Span.StartsWith(prefix))
            {
                return entry[prefix.Length..];
            }
        }

        return null;
    }

    // REPO_FULL/<number>, the board caches' key
    private static byte[] Key(PullRequestPathRequest request)
    {
        return [.. request.RepositoryFull.Span, (byte)'/', .. request.Number.Span];
    }

    private static string Verdict(byte[] answer)
    {
        return Field(answer: PullRequestRead.Records(answer), index: 1);
    }

    private static string Field(IReadOnlyList<byte[]> answer, int index)
    {
        return answer.Count > index ? Encoding.UTF8.GetString(answer[index]) : string.Empty;
    }
}
