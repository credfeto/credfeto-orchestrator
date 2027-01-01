using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.GitHub;

public sealed class GitHubReader : IGitHubReader
{
    private const string PR_LIST = "pr_list";
    private const string PR_CHECKS = "pr_checks";
    private const string AUTH_STATUS = "auth_status";
    private const string PR_VIEW = "pr_view";
    private const string BRANCH_COMPARE = "branch_compare";
    private const string PR_COMMENTS = "pr_comments";
    private const string CLOSING_ISSUE_LABELS = "closing_issue_labels";
    private const string APP_PREFIX = "app/";
    private const string BOT_SUFFIX = "[bot]";
    private const string REPO_COLLABORATORS = "repo_collaborators";
    private const string REPO_INVITATION_LIST = "repo_invitation_list";
    private const string WORKFLOW_BOARD_ITEMS = "workflow_board_items";
    private const string WORKFLOW_STATUS_CHECK = "workflow_status_check";

    private readonly IMcpToolCaller _tools;

    public GitHubReader(IMcpToolCaller tools)
    {
        this._tools = tools;
    }

    public async ValueTask<IReadOnlyList<int>> OpenPullRequestsOnHeadAsync(
        string repository,
        string head,
        CancellationToken cancellationToken
    )
    {
        PullRequestListResult result = await this.CallAsync(
            tool: PR_LIST,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                ["head"] = McpArgument.Of(head),
            },
            typeInfo: GitHubJsonContext.Default.PullRequestListResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<PullRequestListResultEntry?> entries = result.PullRequests ?? throw Unexpected(PR_LIST);

        // The server lists by number, oldest first; gh pr list, which the shell version reads, lists newest first
        return
        [
            .. entries
                .Select(entry => entry is { Number: > 0 } valid ? valid.Number : throw Unexpected(PR_LIST))
                .OrderDescending(),
        ];
    }

    public async ValueTask<int?> OwnOpenPullRequestAsync(
        string repository,
        string me,
        string creator,
        bool includeBlocked,
        CancellationToken cancellationToken
    )
    {
        PullRequestListResult result = await this.CallAsync(
            tool: PR_LIST,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
            },
            typeInfo: GitHubJsonContext.Default.PullRequestListResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<PullRequestListResultEntry?> entries = result.PullRequests ?? throw Unexpected(PR_LIST);
        IReadOnlyList<int> candidates =
        [
            .. entries
                .Select(Own)
                .Where(entry =>
                    (IsAuthor(author: entry.Author, me: me, creator: creator) || !IsApp(entry.Author))
                    && (includeBlocked || !IsBlocked(entry.Labels))
                )
                .Select(entry => entry.Number)
                .OrderDescending(),
        ];

        return await this.FirstOwnedAsync(
            repository: repository,
            candidates: candidates,
            me: me,
            creator: creator,
            cancellationToken: cancellationToken
        );
    }

    // The first candidate the bot owns; one whose owner cannot be read is passed over, so one broken pull request does
    // not hide a later one, but when no candidate is the bot's after such a failure the read fails, as "none" would
    // let the Issue open a second pull request
    private async ValueTask<int?> FirstOwnedAsync(
        string repository,
        IReadOnlyList<int> candidates,
        string me,
        string creator,
        CancellationToken cancellationToken
    )
    {
        GitHubReadException? failure = null;

        foreach (int candidate in candidates)
        {
            try
            {
                if (
                    await this.BotOwnsPullRequestAsync(
                        repository: repository,
                        pullRequest: candidate,
                        me: me,
                        creator: creator,
                        cancellationToken: cancellationToken
                    )
                )
                {
                    return candidate;
                }
            }
            catch (GitHubReadException exception)
            {
                failure = exception;
            }
        }

        return failure is null ? null : throw failure;
    }

    // Every entry is checked, not only those the filter keeps, so a list in another shape always fails the read
    private static OwnPullRequest Own(PullRequestListResultEntry? entry)
    {
        return
            entry is { Number: > 0, Author: not null, Labels: not null } valid
            && valid.Labels.All(label => label is not null)
            ? new(Number: valid.Number, Author: valid.Author, Labels: [.. valid.Labels.OfType<string>()])
            : throw Unexpected(PR_LIST);
    }

    // The server writes "-" for a pull request GitHub gives no author, where gh gives none, which own_pr_author and the
    // issue stand-off read as an empty login
    private static string Login(string author)
    {
        return StringComparer.Ordinal.Equals(x: author, y: "-") ? string.Empty : author;
    }

    private static bool IsAuthor(string author, string me, string creator)
    {
        string login = Login(author);

        return StringComparer.OrdinalIgnoreCase.Equals(x: login, y: me)
            || StringComparer.OrdinalIgnoreCase.Equals(x: login, y: creator);
    }

    private static bool IsApp(string author)
    {
        return author.StartsWith(value: APP_PREFIX, comparisonType: StringComparison.Ordinal);
    }

    private static bool IsBlocked(IReadOnlyList<string> labels)
    {
        return labels.Any(label => StringComparer.OrdinalIgnoreCase.Equals(x: label, y: "blocked"));
    }

    public async ValueTask<bool> BranchRequiresStatusChecksAsync(
        string repository,
        string branch,
        CancellationToken cancellationToken
    )
    {
        // pr_checks in its required-only mode lists the branch's required check names and judges nothing
        BranchRequiredChecksResult result = await this.CallAsync(
            tool: PR_CHECKS,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                ["branch"] = McpArgument.Of(branch),
                ["requiredOnly"] = McpArgument.Of(true),
            },
            typeInfo: GitHubJsonContext.Default.BranchRequiredChecksResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<string?> checks = result.Checks ?? throw Unexpected(PR_CHECKS);

        return checks.Count switch
        {
            0 => false,
            _ when checks.All(check => !string.IsNullOrEmpty(check)) => true,
            _ => throw Unexpected(PR_CHECKS),
        };
    }

    public async ValueTask<string> CurrentLoginAsync(CancellationToken cancellationToken)
    {
        AuthStatusResult result = await this.CallAsync(
            tool: AUTH_STATUS,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            typeInfo: GitHubJsonContext.Default.AuthStatusResult,
            cancellationToken: cancellationToken
        );

        return result.Login ?? throw Unexpected(AUTH_STATUS);
    }

    public async ValueTask<IReadOnlyList<OpenPullRequestReferences>> OpenPullRequestsWithClosingIssuesAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        PullRequestListResult result = await this.CallAsync(
            tool: PR_LIST,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                ["closingIssues"] = McpArgument.Of(true),
            },
            typeInfo: GitHubJsonContext.Default.PullRequestListResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<PullRequestListResultEntry?> entries = result.PullRequests ?? throw Unexpected(PR_LIST);

        return [.. entries.Select(References).OrderByDescending(entry => entry.Number)];
    }

    private static OpenPullRequestReferences References(PullRequestListResultEntry? entry)
    {
        return
            entry is { Number: > 0, Author: not null, Head: not null, ClosingIssues: not null } valid
            && valid.ClosingIssues.All(issue => issue is { Number: > 0 })
            ? new(
                Number: valid.Number,
                Author: Login(valid.Author),
                ClosingIssues: [.. valid.ClosingIssues.OfType<ClosingIssueResult>().Select(issue => issue.Number)],
                Head: valid.Head
            )
            : throw Unexpected(PR_LIST);
    }

    public async ValueTask<bool> BotOwnsPullRequestAsync(
        string repository,
        int pullRequest,
        string me,
        string creator,
        CancellationToken cancellationToken
    )
    {
        PullRequestViewResult result = await this.PullRequestViewAsync(
            repository: repository,
            pullRequest: pullRequest,
            fields: ["author", "assignees"],
            cancellationToken: cancellationToken
        );

        string author = Login(result.Author ?? throw Unexpected(PR_VIEW));
        string[] assignees = (result.Assignees ?? throw Unexpected(PR_VIEW)).Split(
            separator: ',',
            options: StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
        );

        return PullRequestOwnership.BotOwns(author: author, assignees: assignees, me: me, creator: creator);
    }

    public async ValueTask<int> BranchBehindByAsync(
        string repository,
        string baseBranch,
        string headBranch,
        CancellationToken cancellationToken
    )
    {
        BranchCompareResult result = await this.CallAsync(
            tool: BRANCH_COMPARE,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                ["base"] = McpArgument.Of(baseBranch),
                ["head"] = McpArgument.Of(headBranch),
            },
            typeInfo: GitHubJsonContext.Default.BranchCompareResult,
            cancellationToken: cancellationToken
        );

        return result.BehindBy is { } behindBy and >= 0 ? behindBy : throw Unexpected(BRANCH_COMPARE);
    }

    public async ValueTask<PullRequestComments> PullRequestCommentsAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        // Exact bodies: GitHub's REST API, which the shell version reads, keeps a body's trailing line breaks
        PullRequestCommentsResult result = await this.CallAsync(
            tool: PR_COMMENTS,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                ["pr"] = McpArgument.Of(pullRequest),
                ["exactBodies"] = McpArgument.Of(true),
            },
            typeInfo: GitHubJsonContext.Default.PullRequestCommentsResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<PullRequestCommentResult?> comments = result.Comments ?? throw Unexpected(PR_COMMENTS);
        IReadOnlyList<PullRequestThreadResult?> threads = result.Threads ?? throw Unexpected(PR_COMMENTS);

        // The server groups inline comments by thread; the REST listing the shell version reads is in id order
        return new(
            Comments: [.. comments.Select(TopLevelComment).OrderBy(comment => comment.Id)],
            ReviewComments: [.. threads.SelectMany(ReviewComments).OrderBy(comment => comment.Id)]
        );
    }

    private static PullRequestComment TopLevelComment(PullRequestCommentResult? comment)
    {
        return
            comment is { Author: not null, Body: not null, CreatedAt: not null, UpdatedAt: not null } valid
            && CommentId(valid.Id) is { } id
            ? new(
                Id: id,
                Login: RestLogin(valid.Author),
                Body: valid.Body,
                CreatedAt: valid.CreatedAt,
                UpdatedAt: valid.UpdatedAt
            )
            : throw Unexpected(PR_COMMENTS);
    }

    private static IEnumerable<PullRequestReviewComment> ReviewComments(PullRequestThreadResult? thread)
    {
        return thread is { Path: not null, Comments: not null } valid
            ? valid.Comments.Select(comment => ReviewComment(path: valid.Path, comment: comment))
            : throw Unexpected(PR_COMMENTS);
    }

    private static PullRequestReviewComment ReviewComment(string path, PullRequestCommentResult? comment)
    {
        return
            comment is { Author: not null, Body: not null, UpdatedAt: not null } valid && CommentId(valid.Id) is { } id
            ? new(Id: id, Login: RestLogin(valid.Author), Path: path, Body: valid.Body, UpdatedAt: valid.UpdatedAt)
            : throw Unexpected(PR_COMMENTS);
    }

    private static long? CommentId(string? id)
    {
        return
            !string.IsNullOrEmpty(id)
            && long.TryParse(
                s: id,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out long value
            )
            && value > 0
            ? value
            : null;
    }

    // The login as GitHub's REST API gives it: a GitHub App's bot account is "<slug>[bot]" there, another kind of
    // account its bare login, and a deleted account has none
    private static string? RestLogin(string author)
    {
        if (author.Length == 0)
        {
            return null;
        }

        if (author.StartsWith(value: APP_PREFIX, comparisonType: StringComparison.Ordinal))
        {
            return author[APP_PREFIX.Length..] + BOT_SUFFIX;
        }

        int kind = author.IndexOf('/', StringComparison.Ordinal);

        return kind < 0 ? author : author[(kind + 1)..];
    }

    public async ValueTask<IReadOnlyList<int>> PullRequestClosingIssuesAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        PullRequestViewResult result = await this.PullRequestViewAsync(
            repository: repository,
            pullRequest: pullRequest,
            fields: ["closing-issues"],
            cancellationToken: cancellationToken
        );

        IReadOnlyList<ClosingIssueResult?> issues = result.ClosingIssues ?? throw Unexpected(PR_VIEW);

        return [.. issues.Select(issue => issue is { Number: > 0 } valid ? valid.Number : throw Unexpected(PR_VIEW))];
    }

    public async ValueTask<IReadOnlyList<string>> ClosingIssueLabelsAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        ClosingIssueLabelsResult result = await this.CallAsync(
            tool: CLOSING_ISSUE_LABELS,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                ["pr"] = McpArgument.Of(pullRequest),
            },
            typeInfo: GitHubJsonContext.Default.ClosingIssueLabelsResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<string?> labels = result.Labels ?? throw Unexpected(CLOSING_ISSUE_LABELS);

        return
        [
            .. labels.Select(label => string.IsNullOrEmpty(label) ? throw Unexpected(CLOSING_ISSUE_LABELS) : label),
        ];
    }

    // pr_view asked for the fields a read uses
    private ValueTask<PullRequestViewResult> PullRequestViewAsync(
        string repository,
        int pullRequest,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        return this.CallAsync(
            tool: PR_VIEW,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                ["pr"] = McpArgument.Of(pullRequest),
                ["fields"] = McpArgument.Of(fields),
            },
            typeInfo: GitHubJsonContext.Default.PullRequestViewResult,
            cancellationToken: cancellationToken
        );
    }

    public async ValueTask<IReadOnlyList<string>> RepositoryCollaboratorsAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        RepositoryCollaboratorsResult result = await this.CallAsync(
            tool: REPO_COLLABORATORS,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
            },
            typeInfo: GitHubJsonContext.Default.RepositoryCollaboratorsResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<RepositoryCollaboratorsResultEntry?> entries = result.Collaborators
            ?? throw Unexpected(REPO_COLLABORATORS);

        return
        [
            .. entries.Select(entry =>
                entry is { Login.Length: > 0 } valid ? valid.Login : throw Unexpected(REPO_COLLABORATORS)
            ),
        ];
    }

    public async ValueTask<IReadOnlyList<RepositoryInvitation>> RepositoryInvitationsAsync(
        string owner,
        CancellationToken cancellationToken
    )
    {
        RepositoryInvitationsResult result = await this.CallAsync(
            tool: REPO_INVITATION_LIST,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["owner"] = McpArgument.Of(owner),
            },
            typeInfo: GitHubJsonContext.Default.RepositoryInvitationsResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<RepositoryInvitationsResultEntry?> entries = result.Invitations
            ?? throw Unexpected(REPO_INVITATION_LIST);

        return [.. entries.Select(Invitation)];
    }

    private static RepositoryInvitation Invitation(RepositoryInvitationsResultEntry? entry)
    {
        return entry is { Id.Length: > 0, Repository.Length: > 0, Expired: { } expired }
            ? new(Id: entry.Id, Repository: entry.Repository, Expired: expired)
            : throw Unexpected(REPO_INVITATION_LIST);
    }

    public async ValueTask<IReadOnlyList<PullRequestCheck>> PullRequestChecksAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        // Exact names: the GraphQL rollup the shell version reads keeps a name's line breaks and spaces
        PullRequestViewResult result = await this.CallAsync(
            tool: PR_VIEW,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                ["pr"] = McpArgument.Of(pullRequest),
                ["fields"] = McpArgument.Of(["checks"]),
                ["exactCheckNames"] = McpArgument.Of(true),
            },
            typeInfo: GitHubJsonContext.Default.PullRequestViewResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<PullRequestCheckResult?> checks = result.Checks ?? throw Unexpected(PR_VIEW);

        return [.. checks.Select(Check)];
    }

    // A server older than workflow-mcp #188 lists the checks without GitHub's required flag
    private static PullRequestCheck Check(PullRequestCheckResult? check)
    {
        return check switch
        {
            { Name: { } name, Required: { } required } => new(Name: name, Required: required),
            { Name: not null } => throw new McpServerOutdatedException(
                $"the cfwf MCP server's {PR_VIEW} checks carry no required flag"
            ),
            _ => throw Unexpected(PR_VIEW),
        };
    }

    public async ValueTask<int> CommitRunningCheckRunsAsync(
        string repository,
        string sha,
        CancellationToken cancellationToken
    )
    {
        // pr_checks counts every check run on the commit that is still running, whichever checks it judges
        PrChecksRunningResult result = await this.CallAsync(
            tool: PR_CHECKS,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                ["sha"] = McpArgument.Of(sha),
                ["all"] = McpArgument.Of(true),
            },
            typeInfo: GitHubJsonContext.Default.PrChecksRunningResult,
            cancellationToken: cancellationToken
        );

        return result.RunningCheckRuns is { } running and >= 0 ? running : throw Unexpected(PR_CHECKS);
    }

    public async ValueTask<IReadOnlyList<BoardItem>> BoardItemsAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        BoardItemsResult result = await this.CallAsync(
            tool: WORKFLOW_BOARD_ITEMS,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
            },
            typeInfo: GitHubJsonContext.Default.BoardItemsResult,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<BoardItemsResultEntry?> entries = result.Items ?? throw Unexpected(WORKFLOW_BOARD_ITEMS);
        List<BoardItem> items = [];

        foreach (BoardItemsResultEntry? entry in entries)
        {
            BoardItem? item = Item(entry);

            if (item is not null)
            {
                items.Add(item);
            }
        }

        return items;
    }

    // A card with no Status is left out; a card in any other shape fails the read
    private static BoardItem? Item(BoardItemsResultEntry? entry)
    {
        if (entry is not { Kind: { } kind, Repository: { Length: > 0 } repository, Number: > 0 })
        {
            throw Unexpected(WORKFLOW_BOARD_ITEMS);
        }

        bool pullRequest = kind switch
        {
            "PullRequest" => true,
            "Issue" => false,
            _ => throw Unexpected(WORKFLOW_BOARD_ITEMS),
        };

        return string.IsNullOrEmpty(entry.State)
            ? null
            : new(PullRequest: pullRequest, Repository: repository, Number: entry.Number.Value, State: entry.State);
    }

    public async ValueTask<BoardItemStatus> BoardItemStatusAsync(
        string repository,
        bool pullRequest,
        int number,
        CancellationToken cancellationToken
    )
    {
        BoardStatusResult result = await this.CallAsync(
            tool: WORKFLOW_STATUS_CHECK,
            arguments: new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["repo"] = McpArgument.Of(repository),
                [pullRequest ? "pr" : "issue"] = McpArgument.Of(number),
            },
            typeInfo: GitHubJsonContext.Default.BoardStatusResult,
            cancellationToken: cancellationToken
        );

        return result switch
        {
            { Outcome: "Found", State: { Length: > 0 } state } => new(OnBoard: true, State: state),
            { Outcome: "Unset" } => new(OnBoard: true, State: string.Empty),
            { Outcome: "NotOnBoard" } => new(OnBoard: false, State: string.Empty),
            _ => throw Unexpected(WORKFLOW_STATUS_CHECK),
        };
    }

    private async ValueTask<T> CallAsync<T>(
        string tool,
        IReadOnlyDictionary<string, JsonElement> arguments,
        JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken
    )
        where T : class
    {
        string json = await this._tools.CallAsync(
            tool: tool,
            arguments: arguments,
            cancellationToken: cancellationToken
        );

        try
        {
            return JsonSerializer.Deserialize(json: json, jsonTypeInfo: typeInfo) ?? throw Unexpected(tool);
        }
        catch (JsonException exception)
        {
            throw new GitHubReadException(
                message: $"the cfwf MCP server's {tool} result is not valid JSON",
                innerException: exception
            );
        }
    }

    private static GitHubReadException Unexpected(string tool)
    {
        return new($"the cfwf MCP server's {tool} result is not in the expected shape");
    }
}
