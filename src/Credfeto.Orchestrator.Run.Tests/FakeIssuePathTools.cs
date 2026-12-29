using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// IssuePath's reads and writes as a test sets them: each call recorded by name, each info and warn line and comment kept
internal sealed class FakeIssuePathTools : IIssuePathTools
{
    public List<string> Calls { get; } = [];

    public List<string> Lines { get; } = [];

    public List<string> Comments { get; } = [];

    public bool GitDirectory { get; set; } = true;

    public string? Branch { get; set; } = "main";

    public bool Fetched { get; set; } = true;

    public int? OnOrigin { get; set; } = 0;

    public string? Changes { get; set; } = string.Empty;

    public bool CheckedOut { get; set; } = true;

    public bool Rebased { get; set; } = true;

    public string? Stale { get; set; }

    public int? OpenCount { get; set; } = 1;

    public (int Total, int Idle)? Counts { get; set; } = (0, 0);

    // The plan-block marker's answer
    public bool? PlanBlock { get; set; } = true;

    public bool Marks { get; set; } = true;

    public string Saved { get; set; } = string.Empty;

    public string Diagnostic { get; set; } = string.Empty;

    // How many live reads of the labels show Blocked missing before one shows it
    public int LabelMisses { get; set; }

    public string? Candidates { get; set; } = string.Empty;

    // The pull requests the bot owns; any other is someone else's; null for owners that cannot be read
    public HashSet<string>? BotOwned { get; set; } = [with(StringComparer.Ordinal)];

    // The entry's answers: the Issue, its fields, its assignees' stand-off and the trusted logins
    public string? Json { get; set; } = IssuePaths.NO_PLAN;

    public IssueFields? Fields { get; set; } = new(State: "OPEN", Title: "T", Blocked: false);

    public string? Assignees { get; set; } = "none";

    public string? Logins { get; set; } = """["owner","helper-app"]""";

    // The markers other than plan-block, by kind; any other is absent
    public Dictionary<string, bool?> Markers { get; } = [with(StringComparer.Ordinal)];

    // The markers a clear cannot remove
    public HashSet<string> KeptMarkers { get; } = [with(StringComparer.Ordinal)];

    public bool GoneLive { get; set; } = true;

    public bool Saves { get; set; } = true;

    public bool TakeoverChecked { get; set; }

    public bool TakeoverMarks { get; set; } = true;

    public bool Tags { get; set; } = true;

    // The board's answers: the Approved listing, the item listing and the Issue's card
    public bool? Approved { get; set; } = false;

    public List<(string Key, string OptionId)> Listing { get; } = [];

    public (string Presence, string OptionId) Card { get; set; } = ("absent", "");

    public void Info(string message)
    {
        this.Lines.Add("info: " + message);
    }

    public void Warn(string message)
    {
        this.Lines.Add("warn: " + message);
    }

    public bool HasGitDirectory(IssuePathRequest request)
    {
        return this.Record(name: "git-dir", answer: this.GitDirectory);
    }

    public string? CurrentBranch(IssuePathRequest request)
    {
        return this.Record(name: "current-branch", answer: this.Branch);
    }

    public string? StaleIssueBranch(IssuePathRequest request)
    {
        return this.Record(name: "stale-issue-branch", answer: this.Stale);
    }

    public int? OpenPullRequestCount(IssuePathRequest request, string branch)
    {
        return this.Record(name: "open-pr-count " + branch, answer: this.OpenCount);
    }

    public bool FetchPrune(IssuePathRequest request)
    {
        return this.Record(name: "fetch-prune", answer: this.Fetched);
    }

    public int? OriginBranchExists(IssuePathRequest request, string branch)
    {
        return this.Record(name: "origin-branch-exists " + branch, answer: this.OnOrigin);
    }

    public string? PorcelainStatus(IssuePathRequest request)
    {
        return this.Record(name: "porcelain-status", answer: this.Changes);
    }

    public bool ForceCheckoutMain(IssuePathRequest request)
    {
        return this.Record(name: "checkout main", answer: this.CheckedOut);
    }

    public bool RebaseOntoOriginMain(IssuePathRequest request)
    {
        return this.Record(name: "rebase", answer: this.Rebased);
    }

    public (int Total, int Idle)? InvocationCounts(IssuePathRequest request)
    {
        return this.Record(name: "invocations", answer: this.Counts);
    }

    public bool? Marked(IssuePathRequest request, string kind)
    {
        bool? answer = StringComparer.Ordinal.Equals(x: kind, y: "plan-block")
            ? this.PlanBlock
            : this.Markers.GetValueOrDefault(key: kind, defaultValue: false);

        return this.Record(name: "marker " + kind, answer: answer);
    }

    public bool Mark(IssuePathRequest request, string kind)
    {
        return this.Record(name: "mark " + kind, answer: this.Marks);
    }

    public bool Clear(IssuePathRequest request, string kind)
    {
        return this.Record(name: "clear " + kind, answer: !this.KeptMarkers.Contains(kind));
    }

    public string SavedFingerprint(IssuePathRequest request)
    {
        return this.Record(name: "saved-fingerprint", answer: this.Saved);
    }

    public string LastDiagnostic(IssuePathRequest request)
    {
        return this.Record(name: "last-diagnostic", answer: this.Diagnostic);
    }

    public string? Truncate(IssuePathRequest request, string text)
    {
        return this.Record(name: "truncate", answer: text);
    }

    public void AddBlockedLabel(IssuePathRequest request)
    {
        this.Calls.Add("add Blocked");
    }

    public bool BlockedLabelIsLive(IssuePathRequest request)
    {
        this.Calls.Add("Blocked live?");

        if (this.LabelMisses == 0)
        {
            return true;
        }

        --this.LabelMisses;

        return false;
    }

    public void CreateBlockedLabel(IssuePathRequest request)
    {
        this.Calls.Add("create Blocked");
    }

    public void Comment(IssuePathRequest request, string body)
    {
        this.Calls.Add("comment");
        this.Comments.Add(body);
    }

    public string? StandOffCandidates(IssuePathRequest request)
    {
        return this.Record(name: "standoff-candidates", answer: this.Candidates);
    }

    public bool? BotOwns(IssuePathRequest request, string number)
    {
        this.Calls.Add("owner " + number);

        return this.BotOwned?.Contains(number);
    }

    public ValueTask<string?> IssueJsonAsync(IssuePathRequest request, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(this.Record(name: "issue-view", answer: this.Json));
    }

    public IssueFields? IssueFields(IssuePathRequest request, string issueJson)
    {
        return this.Record(name: "issue-fields", answer: this.Fields);
    }

    public string? IssueStandOff(IssuePathRequest request)
    {
        return this.Record(name: "issue-standoff", answer: this.Assignees);
    }

    public string? TrustedLogins(IssueEntryRequest entry)
    {
        return this.Record(name: "trusted-logins", answer: this.Logins);
    }

    public bool BlockedLabelIsGoneLive(IssuePathRequest request)
    {
        return this.Record(name: "Blocked gone live?", answer: this.GoneLive);
    }

    public bool SaveInvocationCounts(IssuePathRequest request, int total, int idle)
    {
        string counts =
            total.ToString(CultureInfo.InvariantCulture) + " " + idle.ToString(CultureInfo.InvariantCulture);

        return this.Record(name: "save-invocations " + counts, answer: this.Saves);
    }

    public bool ClosedTakeoverChecked(IssuePathRequest request)
    {
        return this.Record(name: "closed-takeover-checked?", answer: this.TakeoverChecked);
    }

    public bool MarkClosedTakeoverChecked(IssuePathRequest request)
    {
        return this.Record(name: "touch closed-takeover-checked", answer: this.TakeoverMarks);
    }

    public bool TagClosedIssuePullRequest(IssuePathRequest request, string number)
    {
        return this.Record(name: "tag " + number, answer: this.Tags);
    }

    public bool? ApprovedOnBoard(IssueEntryRequest entry, string optionId)
    {
        return this.Record(name: "approved-items " + optionId, answer: this.Approved);
    }

    public IReadOnlyList<(string Key, string OptionId)> BoardListing(IssueEntryRequest entry)
    {
        return this.Record(name: "item-statuses", answer: this.Listing);
    }

    public (string Presence, string OptionId) BoardCard(IssueEntryRequest entry)
    {
        return this.Record(name: "item-card", answer: this.Card);
    }

    private T Record<T>(string name, T answer)
    {
        this.Calls.Add(name);

        return answer;
    }
}
