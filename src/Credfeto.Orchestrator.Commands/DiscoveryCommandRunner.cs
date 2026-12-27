using System;
using System.Buffers;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Discovery;
using Credfeto.Orchestrator.GitHub;

namespace Credfeto.Orchestrator.Commands;

// Each command prints what the shell function it replaces prints, and exits with a code its shell caller maps to that
// function's return code
public sealed class DiscoveryCommandRunner
{
    // U+FFFD stands for bytes of the URL that were not UTF-8; a line break would split the gate's one-line answer
    private static readonly SearchValues<char> UnprintableInUrl = SearchValues.Create("\uFFFD\n");

    private readonly IGitHubIncidentGate _health;
    private readonly IPriorityFeed _priorities;
    private readonly ITrustedLoginsReader _trustedLogins;

    public DiscoveryCommandRunner(
        IPriorityFeed priorities,
        ITrustedLoginsReader trustedLogins,
        IGitHubIncidentGate health
    )
    {
        this._priorities = priorities;
        this._trustedLogins = trustedLogins;
        this._health = health;
    }

    public ValueTask<DiscoveryOutcome> RunAsync(DiscoveryCommand command, CancellationToken cancellationToken)
    {
        return command.Read switch
        {
            DiscoveryRead.WORK_ITEMS => throw new ArgumentException(
                message: "work-items reads the list on stdin: call WorkItems",
                paramName: nameof(command)
            ),
            DiscoveryRead.WORK_LIST => throw new ArgumentException(
                message: "work-list reads the list on stdin: call WorkList",
                paramName: nameof(command)
            ),
            DiscoveryRead.ITEM_GATES => throw new ArgumentException(
                message: "item-gates reads the list on stdin: call ItemGates",
                paramName: nameof(command)
            ),
            DiscoveryRead.STANDOFF_CANDIDATES => throw new ArgumentException(
                message: "standoff-candidates reads the open pull requests on stdin: call StandOffCandidates",
                paramName: nameof(command)
            ),
            DiscoveryRead.PR_FIELDS => throw new ArgumentException(
                message: "pr-fields reads the pull request on stdin: call PrFields",
                paramName: nameof(command)
            ),
            DiscoveryRead.PR_FIELDS_FOR => throw new ArgumentException(
                message: "pr-fields-for reads the pull request on stdin: call PrFields",
                paramName: nameof(command)
            ),
            DiscoveryRead.PR_STANDOFF or DiscoveryRead.PR_CI_GATE => throw new ArgumentException(
                message: "pr-standoff and pr-ci-gate read the pull request on stdin: call PrStandOff or PrCiGate",
                paramName: nameof(command)
            ),
            DiscoveryRead.ISSUE_FIELDS or DiscoveryRead.ISSUE_STANDOFF => throw new ArgumentException(
                message: "issue-fields and issue-standoff read the Issue on stdin: call IssueFields or IssueStandOff",
                paramName: nameof(command)
            ),
            DiscoveryRead.QUEUED_ITEMS => throw new ArgumentException(
                message: "queued-items reads the list on stdin: call QueuedItems",
                paramName: nameof(command)
            ),
            DiscoveryRead.BOARD_APPROVED_ITEMS or DiscoveryRead.BOARD_ITEM_STATUSES or DiscoveryRead.BOARD_ITEM_CARD =>
                throw new ArgumentException(
                    message: "the board reads read the board's response on stdin: call BoardRead",
                    paramName: nameof(command)
                ),
            DiscoveryRead.BOARD_RESPONSE_FIELD
            or DiscoveryRead.BOARD_SETUP_ISSUE
            or DiscoveryRead.BOARD_COLLABORATOR_LOOKUP
            or DiscoveryRead.BOARD_COLLABORATOR_INVITE
            or DiscoveryRead.GITHUB_RESPONSE_FIELD
            or DiscoveryRead.GITHUB_RESPONSE_NAMES
            or DiscoveryRead.FEED_RESPONSE_FIELD
            or DiscoveryRead.PROJECT_STATUS_FIELD
            or DiscoveryRead.PROJECT_STATUS_CONVERSION
            or DiscoveryRead.ISSUE_NUMBER_BY_TITLE => throw new ArgumentException(
                message: "the GitHub response reads read the GitHub response on stdin: call BoardWriteRead",
                paramName: nameof(command)
            ),
            _ => this.NetworkReadAsync(command: command, cancellationToken: cancellationToken),
        };
    }

    // The reads that ask the network: the priorities feed (alone, or as main's work list), the trusted logins and
    // GitHub's status page
    private ValueTask<DiscoveryOutcome> NetworkReadAsync(DiscoveryCommand command, CancellationToken cancellationToken)
    {
        return command.Read switch
        {
            DiscoveryRead.PRIORITIES => this.PrioritiesAsync(command: command, cancellationToken: cancellationToken),
            DiscoveryRead.WORK_QUEUE => this.WorkQueueAsync(command: command, cancellationToken: cancellationToken),
            DiscoveryRead.TRUSTED_LOGINS => this.TrustedLoginsAsync(
                command: command,
                cancellationToken: cancellationToken
            ),
            _ => this.GitHubHealthAsync(command: command, cancellationToken: cancellationToken),
        };
    }

    // The two reads of GitHub's status page: github-gate's decision for main, or github-incident's raw answer
    private ValueTask<DiscoveryOutcome> GitHubHealthAsync(DiscoveryCommand command, CancellationToken cancellationToken)
    {
        return command.Read == DiscoveryRead.GITHUB_GATE
            ? this.GitHubGateAsync(command: command, cancellationToken: cancellationToken)
            : this.GitHubIncidentAsync(command: command, cancellationToken: cancellationToken);
    }

    // read_work_item_fields' four fields an item, each ended by a NUL, or exit 3 where the shell's count of the list
    // failed (slice 73 of ~98: the main loop then ends the tick)
    public static DiscoveryOutcome WorkItems(string items)
    {
        string? fields = WorkItemFields.Render(items: items, problem: out string problem);

        return fields is null
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "cannot read the work list: " + problem
            )
            : new(ExitCode: ExitCodes.Success, Printed: fields);
    }

    // read_work_list's count and, with an owner, the filtered list, or exit 3 where jq failed to filter or count it
    public static DiscoveryOutcome WorkList(string items, string? owner)
    {
        string? printed = Discovery.WorkList.Render(items: items, owner: owner, problem: out string problem);

        return printed is null
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "cannot filter and count the work list: " + problem
            )
            : new(ExitCode: ExitCodes.Success, Printed: printed);
    }

    // read_item_gates' ignored setting entries and one gate an item, or exit 3 where work-items fails
    public static DiscoveryOutcome ItemGates(string items, string skipRepos)
    {
        string? printed = Discovery.ItemGates.Render(items: items, skipRepos: skipRepos, problem: out string problem);

        return printed is null
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "cannot check the work items: " + problem
            )
            : new(ExitCode: ExitCodes.Success, Printed: printed);
    }

    // dirty_branch_owned_by_queued_item's queued items of one repository, one tab-separated line an item, or exit 3
    // where jq failed on the list
    public static DiscoveryOutcome QueuedItems(string items, string repository)
    {
        string? printed = Discovery.QueuedItems.Render(
            items: items,
            repository: repository,
            problem: out string problem
        );

        return printed is null
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "cannot read the queued items: " + problem
            )
            : new(ExitCode: ExitCodes.Success, Printed: printed);
    }

    // One Workflow board response read as lib/workflow-board's jq reads it (board_approved_page,
    // board_item_statuses_page, _wf_read_item_card), or exit 3 so the shell reads it with jq
    public static DiscoveryOutcome BoardRead(DiscoveryRead read, string response, string boardId)
    {
        string problem;
        string? printed = read switch
        {
            DiscoveryRead.BOARD_APPROVED_ITEMS => BoardPages.ApprovedItems(
                page: response,
                optionId: boardId,
                problem: out problem
            ),
            DiscoveryRead.BOARD_ITEM_STATUSES => BoardPages.ItemStatuses(page: response, problem: out problem),
            DiscoveryRead.BOARD_ITEM_CARD => BoardPages.ItemCard(
                response: response,
                projectId: boardId,
                problem: out problem
            ),
            _ => throw new ArgumentOutOfRangeException(paramName: nameof(read), actualValue: read, message: null),
        };

        return printed is null
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "refusing the Workflow board response, which the shell reads itself: " + problem
            )
            : new(ExitCode: ExitCodes.Success, Printed: printed);
    }

    // One GitHub response read as the shell reads it: around a Workflow board write as lib/workflow-board reads it
    // (gh's --jq filter for board-response-field and board-setup-issue, the shell's jq for the collaborator reads), and
    // outside the board (gh's --jq filter for github-response-field and issue-number-by-title, which reads the issue
    // list as board-setup-issue does), the NuGet feed's responses as the self-install's jq filters read them
    // (feed-response-field), the Workflow board's status field as lib/project-status reads it (project-status-field),
    // the conversion's responses, option lists, item rows and request bodies (project-status-conversion),
    // or exit 3 so the shell reads it its own way (for the board and GitHub response reads, which the shell no longer
    // reads itself since slice 72 of ~95, exit 3 is a failed read; the feed and project status reads exit 3 exactly
    // where jq fails, since slice 75 of ~98, and for request values that cannot have arrived intact)
    public static DiscoveryOutcome BoardWriteRead(DiscoveryCommand command, string response)
    {
        string problem;
        string? printed = command.Read switch
        {
            DiscoveryRead.BOARD_RESPONSE_FIELD => BoardWrites.ResponseField(
                response: response,
                field: command.BoardId,
                problem: out problem
            ),
            DiscoveryRead.GITHUB_RESPONSE_FIELD => GitHubResponses.ResponseField(
                response: response,
                field: command.BoardId,
                problem: out problem
            ),
            DiscoveryRead.GITHUB_RESPONSE_NAMES => GitHubResponses.ResponseNames(
                response: response,
                field: command.BoardId,
                problem: out problem
            ),
            DiscoveryRead.FEED_RESPONSE_FIELD => FeedResponses.ResponseField(
                response: response,
                field: command.BoardId,
                problem: out problem
            ),
            DiscoveryRead.PROJECT_STATUS_FIELD or DiscoveryRead.PROJECT_STATUS_CONVERSION => ProjectStatusRead(
                command: command,
                input: response,
                problem: out problem
            ),
            DiscoveryRead.BOARD_SETUP_ISSUE or DiscoveryRead.ISSUE_NUMBER_BY_TITLE => BoardWrites.SetupIssueNumber(
                issues: response,
                title: command.BoardId,
                problem: out problem
            ),
            DiscoveryRead.BOARD_COLLABORATOR_LOOKUP => BoardWrites.CollaboratorLookup(
                trustedLogins: response,
                problem: out problem
            ),
            DiscoveryRead.BOARD_COLLABORATOR_INVITE => BoardWrites.CollaboratorInvite(
                lookup: response,
                projectId: command.BoardId,
                count: command.BoardCount,
                problem: out problem
            ),
            _ => throw new ArgumentOutOfRangeException(
                paramName: nameof(command),
                actualValue: command.Read,
                message: null
            ),
        };

        return printed is null
            ? new(ExitCode: ExitCodes.Unparseable, Printed: string.Empty, Problem: FailedRead(command.Read) + problem)
            : new(ExitCode: ExitCodes.Success, Printed: printed);
    }

    private static string FailedRead(DiscoveryRead read)
    {
        return
            read
                is DiscoveryRead.FEED_RESPONSE_FIELD
                    or DiscoveryRead.PROJECT_STATUS_FIELD
                    or DiscoveryRead.PROJECT_STATUS_CONVERSION
            ? "cannot read the input: "
            : "refusing the GitHub response, which the shell reads itself: ";
    }

    // lib/project-status's reads: the Workflow board's status field, or the conversion's
    private static string? ProjectStatusRead(DiscoveryCommand command, string input, out string problem)
    {
        return command.Read == DiscoveryRead.PROJECT_STATUS_CONVERSION
            ? ProjectStatusConversion.Field(input: input, field: command.BoardId, problem: out problem)
            : ProjectStatusFields.Field(json: input, field: command.BoardId, problem: out problem);
    }

    // find_human_taken_over_pr_for_issue's candidates, one number a line, or exit 3 when they cannot be told
    public static DiscoveryOutcome StandOffCandidates(string prs, StandOffRequest request)
    {
        string? printed = Discovery.StandOffCandidates.Render(
            prs: prs,
            issue: request.Issue,
            me: request.Me,
            creator: request.Creator,
            trusted: request.Trusted,
            problem: out string problem
        );

        return printed is null
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "cannot pick the stand-off candidates: " + problem
            )
            : new(ExitCode: ExitCodes.Success, Printed: printed);
    }

    // What main does about the pull request's CI checks (Discovery.PrCiGate): one word and a newline. <pr> is the pull
    // request as the pr-has-pending-ci-checks predicate reads it
    public static DiscoveryOutcome PrCiGate(string pr, PrCiGateRequest request)
    {
        if (!OperatingSystem.IsLinux())
        {
            return new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "pr-ci-gate reads the pull request's state file as the shell does, which needs Linux"
            );
        }

        return new(
            ExitCode: ExitCodes.Success,
            Printed: Discovery.PrCiGate.Decide(
                pr: pr,
                stateFile: request.StateFile,
                headSha: request.HeadSha,
                now: request.Now,
                timeoutMinutes: request.TimeoutMinutes
            )
        );
    }

    // Whether main stands off the pull request (Discovery.PrStandOff): one word and a newline, or exit 3 where
    // read_pr_fields' read fails on it, which main never asks about. <pr> is the pull request as jq reads it,
    // <commitsText> as the commits-have-author-identity predicate reads it. For one the bot drives because it is
    // assigned to it (#1745) the answer is none and the problem names it, for the log on stderr
    public static DiscoveryOutcome PrStandOff(string pr, string commitsText, PrStandOffRequest request)
    {
        string? answer = Discovery.PrStandOff.Decide(
            pr: pr,
            commitsText: commitsText,
            me: request.Me,
            email: request.Email,
            creator: request.Creator,
            trustedUsers: request.TrustedUsers,
            problem: out string problem,
            note: out string note
        );

        if (answer is null)
        {
            return new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "cannot decide the pull request stand-off: " + problem
            );
        }

        return note.Length == 0
            ? new(ExitCode: ExitCodes.Success, Printed: answer)
            : new(ExitCode: ExitCodes.Success, Printed: answer, Problem: note);
    }

    // read_pr_fields' twenty fields of the pull request, each ended by a NUL, or exit 3 where jq fails on it, so the
    // read fails and the shell skips the item
    public static DiscoveryOutcome PrFields(string pr)
    {
        return PrFields(pr: pr, me: null);
    }

    // As PrFields, with the assignee answer for <me> as a twenty-first field when it is not null (pr-fields-for)
    public static DiscoveryOutcome PrFields(string pr, string? me)
    {
        string? fields = Discovery.PrFields.Render(pr: pr, me: me, problem: out string problem);

        return fields is null
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "cannot read the pull request's fields: " + problem
            )
            : new(ExitCode: ExitCodes.Success, Printed: fields);
    }

    // read_issue_fields' four fields of the Issue, each ended by a NUL, or exit 3 where jq fails on it, so the read fails
    // and the shell skips the item
    public static DiscoveryOutcome IssueFields(string issue, string? me)
    {
        string? fields = Discovery.IssueFields.Render(issue: issue, me: me, problem: out string problem);

        return fields is null
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "cannot read the Issue's fields: " + problem
            )
            : new(ExitCode: ExitCodes.Success, Printed: fields);
    }

    // Whether main stands off the Issue (Discovery.IssueStandOff): one word and a newline, or exit 3 where
    // read_issue_fields' read fails on it, which main never asks about
    public static DiscoveryOutcome IssueStandOff(string issue, string me)
    {
        string? answer = Discovery.IssueStandOff.Decide(issue: issue, me: me, problem: out string problem);

        return answer is null
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "cannot decide the Issue stand-off: " + problem
            )
            : new(ExitCode: ExitCodes.Success, Printed: answer);
    }

    // main's work list (WorkQueueAnswer), exit 0: a feed that could not be read, or answered with something other than the
    // expected JSON, is an answer too ("unreachable" or "unparseable" and the URL asked), its problem reported on stderr
    // as discovery priorities reports it, since main warns, alerts and stops on each in its own way. A list main could
    // not read on (filter and count, the items' fields or their gates) is exit 3: main ends the tick
    private async ValueTask<DiscoveryOutcome> WorkQueueAsync(
        DiscoveryCommand command,
        CancellationToken cancellationToken
    )
    {
        PriorityFeedResult result = await this._priorities.FetchAsync(
            url: command.Endpoint,
            user: command.User,
            retry: command.Retry,
            cancellationToken: cancellationToken
        );

        if (result.Status != PriorityFeedStatus.FETCHED)
        {
            DiscoveryOutcome failed = FeedFailure(result: result, attempts: command.Retry.Attempts);
            string status =
                result.Status == PriorityFeedStatus.UNPARSEABLE
                    ? WorkQueueAnswer.UNPARSEABLE
                    : WorkQueueAnswer.UNREACHABLE;

            return failed with
            {
                ExitCode = ExitCodes.Success,
                Printed = WorkQueueAnswer.Failed(status: status, feed: result.Feed),
            };
        }

        string? printed = WorkQueueAnswer.Render(
            items: result.Items,
            owner: command.Owner,
            skipRepos: command.SkipRepos,
            problem: out string problem
        );

        return printed is null
            ? new(ExitCode: ExitCodes.Unparseable, Printed: string.Empty, Problem: problem)
            : new(ExitCode: ExitCodes.Success, Printed: printed);
    }

    // jq -c prints the filtered feed with a newline, and nothing for a body without a JSON value
    private async ValueTask<DiscoveryOutcome> PrioritiesAsync(
        DiscoveryCommand command,
        CancellationToken cancellationToken
    )
    {
        PriorityFeedResult result = await this._priorities.FetchAsync(
            url: command.Endpoint,
            user: command.User,
            retry: command.Retry,
            cancellationToken: cancellationToken
        );

        if (result.Status != PriorityFeedStatus.FETCHED)
        {
            return FeedFailure(result: result, attempts: command.Retry.Attempts);
        }

        return new(ExitCode: ExitCodes.Success, Printed: result.Items is null ? string.Empty : result.Items + "\n");
    }

    // The feed's two failures as discovery priorities reports them: exit 3 when the feed answered with something other than the expected JSON,
    // exit 1 when it could not be read after every attempt
    private static DiscoveryOutcome FeedFailure(PriorityFeedResult result, int attempts)
    {
        return result.Status == PriorityFeedStatus.UNPARSEABLE
            ? new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: $"the priorities feed at {result.Feed} is not the expected JSON: {result.Problem}"
            )
            : new(
                ExitCode: ExitCodes.Failure,
                Printed: string.Empty,
                Problem: string.Create(
                    provider: CultureInfo.InvariantCulture,
                    $"the priorities feed at {result.Feed} could not be read after {attempts} attempt(s): "
                ) + result.Problem
            );
    }

    // get_trusted_logins prints the array without a newline
    private async ValueTask<DiscoveryOutcome> TrustedLoginsAsync(
        DiscoveryCommand command,
        CancellationToken cancellationToken
    )
    {
        TrustedLoginsRequest request = command.TrustedLogins
            ?? throw new ArgumentException(message: "No trusted logins request", paramName: nameof(command));

        try
        {
            string trusted = await this._trustedLogins.ReadAsync(
                request: request,
                retry: command.Retry,
                cancellationToken: cancellationToken
            );

            return new(ExitCode: ExitCodes.Success, Printed: trusted);
        }
        catch (GitHubReadException exception)
        {
            return new(
                ExitCode: ExitCodes.Failure,
                Printed: string.Empty,
                Problem: string.Create(
                    provider: CultureInfo.InvariantCulture,
                    $"the collaborators of {request.Repository} could not be read after {command.Retry.Attempts} "
                )
                    + "attempt(s): "
                    + exception.Message
            );
        }
    }

    // github_incident_open prints the incident's line only for a serious or minor incident
    private async ValueTask<DiscoveryOutcome> GitHubIncidentAsync(
        DiscoveryCommand command,
        CancellationToken cancellationToken
    )
    {
        GitHubIncident incident = await this._health.CheckAsync(
            url: new(command.Endpoint),
            rules: command.Rules,
            cancellationToken: cancellationToken
        );

        return incident.Kind switch
        {
            GitHubIncidentKind.SERIOUS => new(ExitCode: ExitCodes.Success, Printed: incident.Line + "\n"),
            GitHubIncidentKind.MINOR => new(ExitCode: ExitCodes.MinorIncident, Printed: incident.Line + "\n"),
            GitHubIncidentKind.NONE => new(ExitCode: ExitCodes.NoIncident, Printed: string.Empty),
            _ => new(ExitCode: ExitCodes.Failure, Printed: string.Empty, Problem: incident.Problem),
        };
    }

    // main's GitHub health gate (slice 100 of ~110): the status read and judged as github-incident reads and judges it,
    // and the decision main made from github_incident_open's answer, as one line (GitHubGateAnswer), exit 0. A status
    // that cannot be read still fails open, its problem reported on stderr as github-incident reports it. A URL that is
    // not UTF-8 or holds a line break is refused (exit 3): the URL main printed in its warning could not be printed
    // back byte for byte, or would end the line
    private async ValueTask<DiscoveryOutcome> GitHubGateAsync(
        DiscoveryCommand command,
        CancellationToken cancellationToken
    )
    {
        string endpoint = command.Endpoint;

        if (endpoint.AsSpan().IndexOfAny(UnprintableInUrl) >= 0)
        {
            return new(
                ExitCode: ExitCodes.Refused,
                Printed: string.Empty,
                Problem: "refusing the status URL, which is not UTF-8 or holds a line break"
            );
        }

        if (!Uri.TryCreate(uriString: endpoint, uriKind: UriKind.Absolute, result: out Uri? url))
        {
            return new(
                ExitCode: ExitCodes.Success,
                Printed: GitHubGateAnswer.Unreadable(endpoint),
                Problem: "--url must be an absolute URL"
            );
        }

        GitHubIncident incident = await this._health.CheckAsync(
            url: url,
            rules: command.Rules,
            cancellationToken: cancellationToken
        );

        return new(
            ExitCode: ExitCodes.Success,
            Printed: GitHubGateAnswer.Decide(incident: incident, url: endpoint),
            Problem: incident.Kind == GitHubIncidentKind.UNREADABLE ? incident.Problem : null
        );
    }
}
