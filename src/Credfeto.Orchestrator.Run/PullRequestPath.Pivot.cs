using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// oneshot's pivot (slice 127 of 128 of #252): for an Issue, the open pull request the bot is driving in its repository
// (created by the bot and holding a commit it authored; a Blocked one counts, so the Issue stands off for it), the
// Issue's fetch, fields and state (a closed Issue tags the pull request for investigation once), its Blocked step and
// re-arm, then the pull request's path less the stand-off check, whose unchanged branch also compares the Issue's
// fingerprint: a changed Issue goes on to the Work block
public sealed partial class PullRequestPath
{
    // The died reason for an Issue fingerprint the pivot could not compute
    public const string ISSUE_FINGERPRINT = "issue-fingerprint";

    private PullRequestPathDecision Pivot(PullRequestPathRequest request)
    {
        PullRequestPathDecision item = new() { LogType = "Issue", LogNumber = request.NumberText };
        byte[]? login = request.Login.IsEmpty ? this._steps.ResolveLogin(request) : request.Login.ToArray();

        if (login is null)
        {
            return this.OpenPullRequestsFailed(request: request, item: item);
        }

        item = item with { Login = request.Login.IsEmpty ? login : [] };
        (string? pullRequest, bool failed) = this.BotPullRequest(request: request, login: login);

        if (failed)
        {
            return this.OpenPullRequestsFailed(request: request, item: item);
        }

        if (pullRequest is null)
        {
            return item with { Verdict = PullRequestPathDecision.NoPullRequest };
        }

        if (!IsNumber(pullRequest))
        {
            this._steps.Warn("Non-numeric open PR number from GitHub: " + pullRequest + " - skipping this item");

            return Error(item: item, status: "non-numeric open PR number from GitHub - skipping this item");
        }

        return this.PivotIssue(request: request, login: login, pullRequest: pullRequest, item: item);
    }

    // find_open_nonblocked_pr_for_repo with Blocked candidates included: the first the bot authored a commit on, null
    // for none, and whether the lookup failed (the list, or a candidate's commits when none was found)
    private (string? PullRequest, bool Failed) BotPullRequest(PullRequestPathRequest request, byte[] login)
    {
        IReadOnlyList<string>? candidates = this._steps.OwnOpenPullRequests(request: request, login: login);

        if (candidates is null)
        {
            return (null, true);
        }

        bool scanError = false;
        string repository = Text(request.Repository);

        foreach (string candidate in candidates)
        {
            bool? authored = this._steps.HasBotAuthoredCommit(request: request, login: login, number: candidate);

            if (authored == true)
            {
                return (candidate, false);
            }

            if (authored is null)
            {
                this._steps.Warn(
                    "Failed to fetch commits for PR #" + candidate + " in " + repository + " - continuing scan"
                );
                scanError = true;

                continue;
            }

            this._steps.Warn(
                "PR #"
                    + candidate
                    + " in "
                    + repository
                    + ": created by the bot but has no bot-authored commits - treating as human-driven"
            );
        }

        return (null, scanError);
    }

    private PullRequestPathDecision OpenPullRequestsFailed(PullRequestPathRequest request, PullRequestPathDecision item)
    {
        this._steps.Warn("Failed to query open PRs for " + Text(request.Repository) + SKIPPING);

        return Error(item: item, status: "failed to query open PRs" + SKIPPING);
    }

    // The Issue's checks before the pull request's path
    private PullRequestPathDecision PivotIssue(
        PullRequestPathRequest request,
        byte[] login,
        string pullRequest,
        PullRequestPathDecision item
    )
    {
        byte[]? issueJson = this._steps.FetchIssue(request);

        if (issueJson is null)
        {
            this._steps.Warn("Failed to fetch state for " + IssuePrefix(request) + SKIPPING);

            return Error(item: item, status: "failed to fetch issue state" + SKIPPING);
        }

        item = item with { IssueJson = issueJson };
        (string State, bool Blocked)? fields = this._steps.IssueFields(request: request, issueJson: issueJson);

        if (fields is not { } read)
        {
            this._steps.Warn("Failed to read the fields of " + IssuePrefix(request) + SKIPPING);

            return Error(item: item, status: "failed to read issue fields" + SKIPPING);
        }

        if (read.State.Length == 0)
        {
            this._steps.Warn("Failed to read the state of " + IssuePrefix(request) + SKIPPING);

            return Error(item: item, status: "failed to read issue state" + SKIPPING);
        }

        if (!StringComparer.Ordinal.Equals(x: read.State, y: "OPEN"))
        {
            return this.ClosedIssue(request: request, pullRequest: pullRequest, item: item);
        }

        return this.IssueBlockedEnded(request: request, login: login, blocked: read.Blocked, item: item)
            ?? this.PivotPullRequest(request: request, login: login, pullRequest: pullRequest, item: item);
    }

    // A closed Issue tags its pull request for investigation once (the closed-pr-tagged marker), retried while nothing
    // landed on it
    private PullRequestPathDecision ClosedIssue(
        PullRequestPathRequest request,
        string pullRequest,
        PullRequestPathDecision item
    )
    {
        string repository = Text(request.Repository);

        if (!this._steps.ClosedTagged(request))
        {
            this._steps.Info(
                IssuePrefix(request)
                    + " is no longer open - tagging PR #"
                    + pullRequest
                    + " for investigation and skipping"
            );

            if (!this._steps.TagClosedIssue(request: request, pullRequest: pullRequest))
            {
                this._steps.Warn(
                    "Failed to tag PR #"
                        + pullRequest
                        + " in "
                        + repository
                        + " for closed Issue #"
                        + request.NumberText
                        + " - will retry next tick"
                );
            }
            else if (!this._steps.MarkClosedTagged(request))
            {
                this._steps.Warn(
                    "Failed to write closed-pr-tagged marker for Issue #"
                        + request.NumberText
                        + " - the check will repeat next tick"
                );
            }
        }

        string status = "no longer open - tagging linked PR #" + pullRequest + " for investigation";

        return item with
        {
            Counter = NotOpenCounter,
            Status = status,
        };
    }

    // The Issue's Blocked step: null to go on (un-blocked and re-armed), else the decision that ends the item
    private PullRequestPathDecision? IssueBlockedEnded(
        PullRequestPathRequest request,
        byte[] login,
        bool blocked,
        PullRequestPathDecision item
    )
    {
        string verdict = this._steps.IssueBlocked(request: request, blocked: blocked);

        switch (verdict)
        {
            case PullRequestBlocked.Unblocked:
                return null;
            case PullRequestBlocked.Blocked:
            case PullRequestBlocked.StillBlocked:
                this._steps.Info(IssuePrefix(request) + " is blocked - skipping");
                this._steps.ForgiveIssue(request: request, login: login);

                return item with
                {
                    Counter = BlockedCounter,
                    Status = "blocked - skipping",
                    Notice = "Issue",
                };
            case PullRequestBlocked.Unknown:
                this._steps.Warn(
                    "Skipping "
                        + IssuePrefix(request)
                        + ": could not read or remove its runaway-blocked marker - retrying next tick"
                );

                return Error(item: item, status: MARKER_UNKNOWN) with
                {
                    Serialise = true,
                };
            case PullRequestBlocked.Died:
                return item with { Verdict = PullRequestPathDecision.Died, Reason = "issue-counters" };
            default:
                return this.Unusable(request: request, item: item, step: "Blocked step");
        }
    }

    // The pull request's path: the shared steps, the trusted logins, then the rest with the Issue check
    private PullRequestPathDecision PivotPullRequest(
        PullRequestPathRequest request,
        byte[] login,
        string pullRequest,
        PullRequestPathDecision item
    )
    {
        this._steps.Info(IssuePrefix(request) + ": found open PR #" + pullRequest + " - switching to PR workflow");
        PullRequestPathRequest pull = request.For(System.Text.Encoding.ASCII.GetBytes(pullRequest));
        item = item with { LogType = "PullRequest", LogNumber = pullRequest, OpenPullRequest = pullRequest };
        (PullRequestPathDecision? ended, PullRequestOpenRead? read) = this.ToUnblocked(
            request: pull,
            login: request.Login,
            item: item
        );

        if (read is null)
        {
            return ended ?? this.Unusable(request: pull, item: item, step: "read");
        }

        item = item with { PullRequestJson = read.Json.ToArray(), Fields = Fields(read), Serialise = true };
        (byte[]? logins, bool refused) = this._steps.TrustedLogins(pull);

        if (refused)
        {
            return this.Unusable(request: pull, item: item, step: "trusted logins");
        }

        if (logins is null)
        {
            return item with { Counter = ErrorCounter };
        }

        item = item with { TrustedLogins = logins };
        byte[] issueJson = item.IssueJson;

        return this.Rest(request: pull, read: read, login: login, item: item, issueChanged: () =>
            this.IssueChanged(request: request, issueJson: issueJson, logins: logins, pullRequest: pullRequest)
        );
    }

    // For an unchanged pull request: whether its Issue changed (after main's info line); dies for an Issue fingerprint
    // that could not be computed
    private bool IssueChanged(PullRequestPathRequest request, byte[] issueJson, byte[] logins, string pullRequest)
    {
        string fingerprint = this._steps.IssueFingerprint(request: request, issueJson: issueJson, logins: logins)
            ?? throw new RestDiedException(ISSUE_FINGERPRINT);
        string saved = this._steps.SavedIssueFingerprint(request);

        if (saved.Length > 0 && StringComparer.Ordinal.Equals(x: fingerprint, y: saved))
        {
            return false;
        }

        this._steps.Info(IssuePrefix(request) + " changed - re-running against PR #" + pullRequest);

        return true;
    }

    // "Issue #<number> in <repository>"
    private static string IssuePrefix(PullRequestPathRequest request)
    {
        return "Issue #" + request.NumberText + " in " + Text(request.Repository);
    }

    private static bool IsNumber(string text)
    {
        return text.Length is > 0 and < 10
            && text.AsSpan().IndexOfAnyExceptInRange(lowInclusive: '0', highInclusive: '9') < 0;
    }
}
