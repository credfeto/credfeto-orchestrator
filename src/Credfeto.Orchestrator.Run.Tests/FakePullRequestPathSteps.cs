using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// PullRequestPath's steps with scripted answers: each step's verdict as set, every step taken recorded in order, the
// info and warn lines kept
internal sealed class FakePullRequestPathSteps : IPullRequestPathSteps
{
    public List<string> Taken { get; } = [];

    public List<string> Lines { get; } = [];

    public byte[]? Login { get; set; } = "bot"u8.ToArray();

    public string ReadVerdict { get; set; } = PullRequestRead.Open;

    public bool CarriesBlocked { get; set; }

    public string BlockedVerdict { get; set; } = PullRequestBlocked.Unblocked;

    public string SideVerdict { get; set; } = PullRequestBlockedSide.Blocked;

    public string NoticeVerdict { get; set; } = PullRequestBlockedNotice.Posted;

    public string StandOffVerdict { get; set; } = PullRequestStandOff.None;

    public byte[]? TrustedLoginsAnswer { get; set; } = "[\"owner\"]"u8.ToArray();

    public bool TrustedLoginsRefused { get; set; }

    public string RestVerdict { get; set; } = PullRequestRest.Work;

    public string RestDetail { get; set; } = string.Empty;

    public bool RestRefused { get; set; }

    // The rest asks the Issue check, as an unchanged pull request does, when this is set
    public bool RestChecksIssue { get; set; }

    public bool? IssueChangedAnswer { get; private set; }

    // What github own-open-prs printed: the newest open pull request the bot owns, empty for none, null for a failure
    public string? OwnPullRequest { get; set; } = "7";

    public byte[]? IssueJson { get; set; } = "{\"state\":\"OPEN\"}"u8.ToArray();

    public (string State, bool Blocked)? Fields { get; set; } = ("OPEN", false);

    public bool AlreadyTagged { get; set; }

    public bool Tags { get; set; } = true;

    public bool MarksTagged { get; set; } = true;

    public string IssueBlockedVerdict { get; set; } = PullRequestBlocked.Unblocked;

    public string? IssueFingerprintAnswer { get; set; } = "issue-fp";

    public string SavedIssue { get; set; } = "issue-fp";

    public void Info(string message)
    {
        this.Lines.Add("-> " + message);
    }

    public void Warn(string message)
    {
        this.Lines.Add("! " + message);
    }

    public ValueTask<byte[]?> ResolveLoginAsync(PullRequestPathRequest request, CancellationToken cancellationToken)
    {
        this.Taken.Add("login");

        return ValueTask.FromResult(this.Login);
    }

    public ValueTask<PullRequestPathRead> ReadAsync(
        PullRequestPathRequest request,
        ReadOnlyMemory<byte> login,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(this.Answered(request: request, login: login));
    }

    private PullRequestPathRead Answered(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
    {
        this.Taken.Add("read " + request.NumberText + " as " + Encoding.UTF8.GetString(login.Span));
        PullRequestOpenRead open = new(
            Number: request.Number,
            Repository: request.Repository,
            Blocked: this.CarriesBlocked,
            Json: "{\"pr\":1}"u8.ToArray(),
            Fields: ["OPEN"u8.ToArray(), "false"u8.ToArray()]
        );

        return new(
            Verdict: this.ReadVerdict,
            Open: StringComparer.Ordinal.Equals(x: this.ReadVerdict, y: PullRequestRead.Open) ? open : null
        );
    }

    public string Blocked(PullRequestPathRequest request, PullRequestOpenRead read)
    {
        this.Taken.Add("blocked " + request.NumberText);

        return this.BlockedVerdict;
    }

    public string BlockedSide(PullRequestPathRequest request, PullRequestOpenRead read)
    {
        this.Taken.Add("side");

        return this.SideVerdict;
    }

    public string BlockedNotice(PullRequestPathRequest request)
    {
        this.Taken.Add("notice");

        return this.NoticeVerdict;
    }

    public (string Verdict, byte[] Logins) StandOff(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> login
    )
    {
        this.Taken.Add("standoff as " + Encoding.UTF8.GetString(login.Span));

        return (this.StandOffVerdict, this.TrustedLoginsAnswer ?? []);
    }

    public (byte[]? Logins, bool Refused) TrustedLogins(PullRequestPathRequest request)
    {
        this.Taken.Add("logins");

        return (this.TrustedLoginsRefused ? null : this.TrustedLoginsAnswer, this.TrustedLoginsRefused);
    }

    public ValueTask<PullRequestPathRest> RestAsync(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> login,
        ReadOnlyMemory<byte> trustedLogins,
        Func<bool>? issueChanged,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(this.Rested(request: request, login: login, issueChanged: issueChanged));
    }

    private PullRequestPathRest Rested(
        PullRequestPathRequest request,
        ReadOnlyMemory<byte> login,
        Func<bool>? issueChanged
    )
    {
        this.Taken.Add("rest " + request.NumberText + " as " + Encoding.UTF8.GetString(login.Span));

        if (this.RestChecksIssue && issueChanged is not null)
        {
            try
            {
                this.IssueChangedAnswer = issueChanged();
            }
            catch (RestDiedException died)
            {
                return new(Verdict: PullRequestRest.Died, Detail: died.Message, Records: "r\0"u8.ToArray());
            }

            if (this.IssueChangedAnswer == true)
            {
                return new(Verdict: PullRequestRest.Work, Detail: string.Empty, Records: "r\0"u8.ToArray());
            }
        }

        return new(
            Verdict: this.RestVerdict,
            Detail: this.RestDetail,
            Records: this.RestRefused ? (ReadOnlyMemory<byte>?)null : new ReadOnlyMemory<byte>("r\0"u8.ToArray())
        );
    }

    public string? OwnOpenPullRequest(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
    {
        this.Taken.Add("own-open-prs as " + Encoding.UTF8.GetString(login.Span));

        return this.OwnPullRequest;
    }

    public ValueTask<byte[]?> FetchIssueAsync(PullRequestPathRequest request, CancellationToken cancellationToken)
    {
        this.Taken.Add("issue " + request.NumberText);

        return ValueTask.FromResult(this.IssueJson);
    }

    public (string State, bool Blocked)? IssueFields(PullRequestPathRequest request, ReadOnlyMemory<byte> issueJson)
    {
        this.Taken.Add("issue-fields");

        return this.Fields;
    }

    public bool ClosedTagged(PullRequestPathRequest request)
    {
        return this.AlreadyTagged;
    }

    public bool MarkClosedTagged(PullRequestPathRequest request)
    {
        this.Taken.Add("mark-tagged");

        return this.MarksTagged;
    }

    public bool TagClosedIssue(PullRequestPathRequest request, string pullRequest)
    {
        this.Taken.Add("tag " + pullRequest);

        return this.Tags;
    }

    public string IssueBlocked(PullRequestPathRequest request, bool blocked)
    {
        this.Taken.Add("issue-blocked " + (blocked ? "true" : "false"));

        return this.IssueBlockedVerdict;
    }

    public void ForgiveIssue(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
    {
        this.Taken.Add("forgive");
    }

    public string? IssueFingerprint(
        PullRequestPathRequest request,
        ReadOnlyMemory<byte> issueJson,
        ReadOnlyMemory<byte> logins
    )
    {
        this.Taken.Add("issue-fp " + request.NumberText);

        return this.IssueFingerprintAnswer;
    }

    public string SavedIssueFingerprint(PullRequestPathRequest request)
    {
        return this.SavedIssue;
    }
}
