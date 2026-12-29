using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The GitHub reads after the session (slice 127 of 128 of #252), as lib/fingerprints, lib/github and lib/github-status
// made them: the pull request and Issue JSON (gh, with the retries), the comment lists and the pull request's fields
// (the tool, through the cfwf MCP server), and the tool's predicates and checks over them
public sealed partial class Session
{
    private const string PULL_REQUEST_FIELDS =
        "state,title,body,isDraft,labels,headRefOid,headRefName,baseRefName,comments,reviews,reviewDecision,"
        + "reviewRequests,assignees,milestone,statusCheckRollup,mergeable,mergeStateStatus,autoMergeRequest,author,"
        + "commits,files,isCrossRepository,closingIssuesReferences";

    // fetch_pr_json: the pull request's JSON, or null once every try failed
    private ValueTask<string?> FetchPullRequestJsonAsync(SessionState state, CancellationToken cancellationToken)
    {
        SessionRequest request = state.Request;

        return this.RetriedAsync(state: state, cancellationToken: cancellationToken, read: () =>
            this._tools.GitHub(
                arguments: ["pr", "view", request.ItemId, "--repo", request.RepoFull, "--json", PULL_REQUEST_FIELDS],
                input: null
            )
        );
    }

    // fetch_issue_json
    private ValueTask<string?> FetchIssueJsonAsync(
        SessionState state,
        string number,
        CancellationToken cancellationToken
    )
    {
        SessionRequest request = state.Request;

        return this.RetriedAsync(state: state, cancellationToken: cancellationToken, read: () =>
            this._tools.GitHub(
                arguments:
                [
                    "issue",
                    "view",
                    number,
                    "--repo",
                    request.RepoFull,
                    "--json",
                    "title,body,state,labels,comments,assignees,milestone",
                ],
                input: null
            )
        );
    }

    // fetch_pr_review_comments and fetch_pr_issue_comments (the tool's github pr-review-comments and pr-issue-comments)
    private ValueTask<string?> FetchCommentListAsync(
        SessionState state,
        string read,
        CancellationToken cancellationToken
    )
    {
        SessionRequest request = state.Request;

        return this.RetriedAsync(state: state, cancellationToken: cancellationToken, read: () =>
            this._tools.Tool(
                request: request,
                arguments: ["github", read, "--repo", request.RepoFull, "--pr", request.ItemId],
                input: null,
                quiet: false
            )
        );
    }

    // GH_ITEM_FETCH_RETRY_ATTEMPTS tries, the delay slept between them: what $(...) kept of the first that succeeded
    private async ValueTask<string?> RetriedAsync(
        SessionState state,
        Func<SessionOutput> read,
        CancellationToken cancellationToken
    )
    {
        SessionRequest request = state.Request;
        int attempts = request.Number("GH_ITEM_FETCH_RETRY_ATTEMPTS");
        int delay = request.Number("GH_ITEM_FETCH_RETRY_DELAY_SECS");

        for (int attempt = 1; attempt <= attempts; ++attempt)
        {
            SessionOutput output = read();

            if (output.Status == 0)
            {
                return output.Trimmed;
            }

            if (attempt < attempts && delay > 0)
            {
                await this._tools.PauseAsync(delay, cancellationToken: cancellationToken);
            }
        }

        return null;
    }

    // read_pr_fields: the tool's NUL-ended fields for the pull request (pr-fields-for, with the assignee answer last,
    // when the login is known), or null, with a warning, when they cannot be read
    private string[]? ReadPullRequestFields(SessionState state, string prJson)
    {
        SessionRequest request = state.Request;
        string me = request.Text("GH_ME");
        IReadOnlyList<string> arguments =
            me.Length > 0 ? ["discovery", "pr-fields-for", "--me", me] : ["discovery", "pr-fields"];
        int expected = me.Length > 0 ? 21 : 20;
        string command = request.Command + " " + arguments[0] + " " + arguments[1];
        SessionOutput output = this._tools.Tool(request: request, arguments: arguments, input: prJson, quiet: false);

        if (output.Status != 0)
        {
            this._tools.Warn(
                command + " failed (exit " + Text(output.Status) + "): cannot read the pull request's fields"
            );

            return null;
        }

        string text = output.Text;
        string[] fields = (text.Length > 0 && text[^1] == '\0' ? text[..^1] : text).Split('\0');
        fields = text.Length == 0 ? [] : fields;

        if (fields.Length != expected)
        {
            this._tools.Warn(
                command
                    + " printed "
                    + Text(fields.Length)
                    + " field(s), not "
                    + Text(expected)
                    + ": cannot read the pull request's fields"
            );

            return null;
        }

        if (
            !StringComparer.Ordinal.Equals(x: fields[10], y: "true")
            && !StringComparer.Ordinal.Equals(x: fields[10], y: "false")
        )
        {
            this._tools.Warn(
                command + " cannot tell whether the pull request carries Blocked (a label name only grep can judge)"
            );

            return null;
        }

        return fields;
    }

    // _predicate_with_orchestrator_cmd: the JSON on stdin, each file option's value written to a temporary file
    private SessionOutput Predicate(
        SessionState state,
        string name,
        string json,
        IReadOnlyList<(string Option, string Content)> files,
        IReadOnlyList<string> arguments,
        bool quiet
    )
    {
        List<string> written = [];
        List<string> all = ["predicate", name];

        try
        {
            foreach ((string option, string content) in files)
            {
                string? file = this._tools.TemporaryFile(directory: string.Empty, suffix: ".json");

                if (file is null)
                {
                    return SessionOutput.Of(status: 1, output: string.Empty);
                }

                written.Add(file);
                _ = this._tools.WriteFile(path: file, content: Encoding.UTF8.GetBytes(content));
                all.AddRange([option, file]);
            }

            all.AddRange(arguments);

            return this._tools.Tool(request: state.Request, arguments: all, input: json, quiet: quiet);
        }
        finally
        {
            foreach (string file in written)
            {
                _ = this._tools.Delete(file);
            }
        }
    }

    // pr_json_latest_trusted_comment_timestamp: null when the tool could not work it out
    private string? LatestTrustedComment(
        SessionState state,
        string prJson,
        string trusted,
        string reviewComments,
        string issueComments
    )
    {
        SessionOutput output = this.Predicate(
            state: state,
            name: "pr-latest-trusted-comment-timestamp",
            json: prJson,
            files:
            [
                ("--trusted-file", trusted.Length > 0 ? trusted : "null"),
                ("--review-comments-file", reviewComments.Length > 0 ? reviewComments : "[]"),
                ("--issue-comments-file", issueComments.Length > 0 ? issueComments : "[]"),
            ],
            arguments: ["--exclude-login", state.Request.Text("GH_ME")],
            quiet: false
        );

        return output.Status == 0 ? output.Trimmed : null;
    }

    // fetch_pr_latest_trusted_comment_timestamp: over the JSON given, or one fetched now, with the comments fetched now
    private async ValueTask<string?> FetchLatestTrustedCommentAsync(
        SessionState state,
        string? prJson,
        CancellationToken cancellationToken
    )
    {
        string? json = prJson ?? await this.FetchPullRequestJsonAsync(state, cancellationToken: cancellationToken);
        string trusted = state.Request.Text("FINGERPRINT_TRUSTED");

        if (json is null || trusted.Length == 0)
        {
            return null;
        }

        string? reviewComments = await this.FetchCommentListAsync(
            state: state,
            read: "pr-review-comments",
            cancellationToken: cancellationToken
        );
        string? issueComments = reviewComments is null
            ? null
            : await this.FetchCommentListAsync(
                state: state,
                read: "pr-issue-comments",
                cancellationToken: cancellationToken
            );

        return reviewComments is null || issueComments is null
            ? null
            : this.LatestTrustedComment(
                state: state,
                prJson: json,
                trusted: trusted,
                reviewComments: reviewComments,
                issueComments: issueComments
            );
    }

    // _checks_tool_answers: the check's answer (0 or 1) and what it printed; null, with a warning, for none
    private SessionOutput? Checks(SessionState state, string query, IReadOnlyList<string> arguments)
    {
        SessionOutput output = this._tools.Tool(
            request: state.Request,
            arguments: ["checks", query, .. arguments],
            input: "\n",
            quiet: true
        );

        if (output.Status is 0 or 1)
        {
            return output;
        }

        this._tools.Warn(state.Request.Command + " checks " + query + " failed (exit " + Text(output.Status) + ")");

        return null;
    }
}
