using System;
using System.Collections.Generic;
using System.Text;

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

    public IReadOnlyList<string>? Candidates { get; set; } = ["7"];

    public Dictionary<string, bool?> Authored { get; } = new(StringComparer.Ordinal) { ["7"] = true };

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

    public byte[]? ResolveLogin(PullRequestPathRequest request)
    {
        this.Taken.Add("login");

        return this.Login;
    }

    public PullRequestPathRead Read(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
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

    public PullRequestPathRest Rest(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> login,
        ReadOnlyMemory<byte> trustedLogins,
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

    public IReadOnlyList<string>? OwnOpenPullRequests(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
    {
        this.Taken.Add("own-open-prs as " + Encoding.UTF8.GetString(login.Span));

        return this.Candidates;
    }

    public bool? HasBotAuthoredCommit(PullRequestPathRequest request, ReadOnlyMemory<byte> login, string number)
    {
        this.Taken.Add("commits " + number);

        return this.Authored.TryGetValue(key: number, value: out bool? authored) ? authored : false;
    }

    public byte[]? FetchIssue(PullRequestPathRequest request)
    {
        this.Taken.Add("issue " + request.NumberText);

        return this.IssueJson;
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
