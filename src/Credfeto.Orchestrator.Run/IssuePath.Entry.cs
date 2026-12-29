using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The entry to an Issue's path when it has no bot-driven pull request (slice 127 of 128 of #252), as oneshot's Issue
// block took it before the board read: the Issue fetched and its fields read, a closed Issue's takeover check, the
// Blocked re-plan, the Blocked skip and the capped reset, the markers re-armed, the assignee stand-off, the trusted
// logins and the board's two answers; then the Issue path itself (Decide), its plan gate unchanged. Any read that
// cannot be told skips the Issue this tick: an Issue that was not read is never worked, and the board's answers come
// only from reads that succeeded
public sealed partial class IssuePath
{
    public const string NotOpenCounter = "not-open";

    public const string BlockedCounter = "blocked";

    private const string OPEN = "OPEN";

    private const string BLOCKED_REPLAN = "blocked-replan";

    // The trusted logins this run fetched, for the shell to cache; empty when it fetched none
    private string _fetchedTrustedLogins = string.Empty;

    public async ValueTask<IssueEntryDecision> EnterAsync(IssueEntryRequest entry, CancellationToken cancellationToken)
    {
        IssuePathRequest request = entry.Path;
        string? json = await this._tools.IssueJsonAsync(request, cancellationToken: cancellationToken);

        if (json is null)
        {
            return IssueEntryDecision.Early(
                this.Failed(request: request, read: "fetch state for", status: "fetch issue state")
            );
        }

        IssueFields? fields = this._tools.IssueFields(request: request, issueJson: json);

        if (fields is null)
        {
            return IssueEntryDecision.Early(
                this.Failed(request: request, read: "read the fields of", status: "read issue fields")
            );
        }

        if (fields.State.Length == 0)
        {
            return IssueEntryDecision.Early(
                this.Failed(request: request, read: "read the state of", status: "read issue state")
            );
        }

        IssuePathRequest read = request with { IssueJson = json };
        IssuePathDecision none = IssuePathDecision.Worked(fingerprint: string.Empty, idleAdvance: false);
        IssueEntryDecision opened = IssueEntryDecision.Early(none) with { State = fields.State, Title = fields.Title };

        if (!StringComparer.Ordinal.Equals(x: fields.State, y: OPEN))
        {
            return this.Finish(template: opened, path: this.Closed(entry: entry, request: read));
        }

        IssueBoardRead board = new(tools: this._tools, entry: entry);
        (IssueEntryDecision template, IssuePathDecision? held) = this.Blocking(
            template: opened,
            request: read,
            blocked: fields.Blocked,
            board: board
        );

        return held is null
            ? this.Open(entry: entry, request: read, template: template, board: board)
            : this.Finish(template: template, path: held);
    }

    // An open Issue the Blocked checks let through: the closed-Issue markers re-armed, then the stand-off, the trusted
    // logins and the board's answers, then the Issue path
    private IssueEntryDecision Open(
        IssueEntryRequest entry,
        IssuePathRequest request,
        IssueEntryDecision template,
        IssueBoardRead board
    )
    {
        _ = this._tools.Clear(request: request, kind: CLOSED_TAKEOVER_CHECKED);
        _ = this._tools.Clear(request: request, kind: "closed-pr-tagged");
        IssuePathDecision? standOff = this.AssigneeStandOff(request);

        if (standOff is not null)
        {
            return this.Finish(template: template, path: standOff);
        }

        string? trusted = this.TrustedLoginsFor(entry);

        if (trusted is null)
        {
            string line = "Failed to fetch trusted collaborators for " + request.Repository + SKIPPING;
            this._tools.Warn(line);

            return this.Finish(
                template: template,
                path: IssuePathDecision.Skipped(counter: ErrorCounter, status: string.Empty)
            );
        }

        IssueEntryDecision reached = template with { TrustedLogins = trusted, BoardReached = true };

        return this.Gated(template: reached, request: request, board: board, trustedAppsJson: entry.TrustedAppsJson);
    }

    // The board's two answers, then the Issue path with them: a board that cannot be read skips the Issue, so neither
    // answer is ever guessed
    private IssueEntryDecision Gated(
        IssueEntryDecision template,
        IssuePathRequest request,
        IssueBoardRead board,
        string trustedAppsJson
    )
    {
        bool? approved = board.Approved();
        bool? orLater = approved is null ? null : board.AtOrPastApproved();

        if (approved is not { } exactly || orLater is not { } atOrPast)
        {
            IssuePathDecision unread = this.SkipWithWarning(
                request: request,
                message: "could not read its Workflow board status - retrying next tick",
                status: "could not read the Workflow board status" + SKIPPING
            );

            return this.Finish(template: template, path: unread);
        }

        IssuePathRequest gated = request with
        {
            PlanApproved = exactly,
            PlanApprovedOrLater = atOrPast,
            TrustedLogins = template.TrustedLogins,
            TrustedUsers = TrustedUsers.From(trustedLogins: template.TrustedLogins, trustedAppsJson: trustedAppsJson),
        };
        IssueEntryDecision decided = this.Finish(template: template, path: this.Decide(gated));

        return decided with
        {
            PlanApprovedOrLater = atOrPast ? "true" : "false",
        };
    }

    private IssueEntryDecision Finish(IssueEntryDecision template, IssuePathDecision path)
    {
        return template with { Path = path, FetchedTrustedLogins = this._fetchedTrustedLogins };
    }

    // get_trusted_logins: the list the shell cached for the repository, else the collaborators read; null when it
    // could not be read
    private string? TrustedLoginsFor(IssueEntryRequest entry)
    {
        if (entry.CachedTrustedLogins.Length > 0)
        {
            return entry.CachedTrustedLogins;
        }

        if (this._fetchedTrustedLogins.Length > 0)
        {
            return this._fetchedTrustedLogins;
        }

        string? fetched = this._tools.TrustedLogins(entry);

        if (string.IsNullOrEmpty(fetched))
        {
            return null;
        }

        this._fetchedTrustedLogins = fetched;

        return fetched;
    }

    // A read that failed: its warning, and the Issue skipped as an error
    private IssuePathDecision Failed(IssuePathRequest request, string read, string status)
    {
        string line = "Failed to " + read + " " + Prefix(request) + SKIPPING;
        this._tools.Warn(line);

        return IssuePathDecision.Skipped(counter: ErrorCounter, status: "failed to " + status + SKIPPING);
    }
}
