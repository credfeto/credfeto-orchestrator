using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;
using Credfeto.Orchestrator.GitHub;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Commands;

public sealed class CommandRunner
{
    private const string PROGRAM = "credfeto-orchestrator";

    private const string USAGE = """
        Usage: credfeto-orchestrator fingerprint pr [--trusted-file <file>] [--review-comments-file <file>] [--schema-version <n>]
               credfeto-orchestrator fingerprint issue [--trusted-file <file>] [--plan-approved <value>] [--schema-version <n>]
               credfeto-orchestrator github open-prs|open-pr-count --repo <owner/repo> --head <branch>
               credfeto-orchestrator github branch-requires-status-checks --repo <owner/repo> --branch <branch>
               credfeto-orchestrator github own-open-prs --repo <owner/repo> --me <login> --creator <login> [--include-blocked true|false]
               credfeto-orchestrator github whoami
               credfeto-orchestrator github open-prs-closing-issues --repo <owner/repo>
               credfeto-orchestrator github pr-commit-authors --repo <owner/repo> --pr <number>
               credfeto-orchestrator github branch-behind-by --repo <owner/repo> --base <branch> --head <branch>
               credfeto-orchestrator github pr-review-comments|pr-issue-comments --repo <owner/repo> --pr <number>
               credfeto-orchestrator github pr-closing-issues|closing-issue-labels --repo <owner/repo> --pr <number>
               credfeto-orchestrator github repo-invitations --owner <owner>
               credfeto-orchestrator prompt issue-claude-md|pr-claude-md|issue-launch|pr-launch|precheck-section
               credfeto-orchestrator prompt check-length --max <n>
               credfeto-orchestrator discovery priorities --url <url> [--user <login>] [--attempts <n>] [--delay-secs <n>]
               credfeto-orchestrator discovery trusted-logins --repo <owner/repo> [--owner <login>] [--whitelist <logins>]
                   [--creator <login>] [--apps <logins>] [--attempts <n>] [--delay-secs <n>]
               credfeto-orchestrator discovery github-incident --url <url> [--component <name>]...
                   [--serious-impact <impact>]... [--outage-status <status>]...
               credfeto-orchestrator discovery github-gate --url <url> [--component <name>]...
                   [--serious-impact <impact>]... [--outage-status <status>]...
               credfeto-orchestrator discovery work-items
               credfeto-orchestrator discovery work-list [--owner <owner>]
               credfeto-orchestrator discovery item-gates [--skip-repos <list>]
               credfeto-orchestrator discovery standoff-candidates --issue <number> --trusted <json>
                   [--me <login>] [--creator <login>]
               credfeto-orchestrator discovery pr-fields
               credfeto-orchestrator discovery pr-fields-for --me <login>
               credfeto-orchestrator discovery pr-standoff --me <login> [--email <email>] [--creator <login>]
                   [--trusted-users <json>]
               credfeto-orchestrator discovery pr-ci-gate --state-file <path> [--head-sha <oid>] --now <seconds>
                   --timeout-minutes <n>
               credfeto-orchestrator discovery issue-fields [--me <login>]
               credfeto-orchestrator discovery issue-standoff --me <login>
               credfeto-orchestrator discovery queued-items --repo <owner/repo>
               credfeto-orchestrator discovery board-approved-items --option-id <id>
               credfeto-orchestrator discovery board-item-statuses
               credfeto-orchestrator discovery board-item-card --project-id <id>
               credfeto-orchestrator discovery board-response-field --field node-id|added-item-id|status-option-id
               credfeto-orchestrator discovery board-setup-issue --title <title>
               credfeto-orchestrator discovery board-collaborator-lookup
               credfeto-orchestrator discovery board-collaborator-invite --project-id <id> --count <n>
               credfeto-orchestrator discovery github-response-field --field allow-auto-merge|auto-merge-armed|issue-texts
               credfeto-orchestrator discovery github-response-names --field label-names
               credfeto-orchestrator discovery feed-response-field --field newest-prerelease-version|newest-stable-version|catalog-entry-url|package-sha512
               credfeto-orchestrator discovery project-status-field --field board-shape|converted|has-all-states|id|legacy-id|removed-workflow-id|status|status-id|status-node
               credfeto-orchestrator discovery project-status-conversion --field <field>
               credfeto-orchestrator discovery issue-number-by-title --title <title>
               credfeto-orchestrator predicate <name> [--<option> <value>]...
               credfeto-orchestrator checks required-check-names --repo <owner/repo> --pr <number>
               credfeto-orchestrator checks has-running-check-runs --repo <owner/repo> --sha <commit>
               credfeto-orchestrator checks stale-workflow --repo <owner/repo> --pr <number>

        fingerprint reads the pull request or issue JSON on stdin and prints its fingerprint, exactly
        as fingerprint_pr_json / fingerprint_issue_json in lib/fingerprints do.

        github asks the cfwf MCP server (ORCHESTRATOR_CFWF_MCP_URL, with the token in
        GH_ENTERPRISE_TOKEN or GH_TOKEN) and prints what the gh call in lib/github it replaces prints:
        open-prs the numbers of the open pull requests on the head branch, newest first, one a line;
        open-pr-count how many there are; branch-requires-status-checks true or false; own-open-prs
        the numbers of the open pull requests authored by --me or --creator, newest first, one a line,
        leaving out those labelled Blocked unless --include-blocked is true; whoami the login the token
        authenticates as; open-prs-closing-issues every open pull request's number, author login, closing
        issue numbers and head branch, newest first, as one line of JSON; pr-commit-authors the login and
        email of each commit author, as one line of JSON; branch-behind-by how many commits --head is
        behind --base; pr-review-comments and pr-issue-comments the pull request's inline review
        comments and top-level comments with the REST fields the shell reads, in id order, as one line
        of JSON; pr-closing-issues the numbers of the issues the pull request closes, one a line;
        closing-issue-labels the labels of those issues, leaving out Blocked, On Hold and On-Hold,
        sorted, one a line; repo-invitations the id, repository and expired flag (true or false) of
        each repository invitation the token's account holds for a repository of --owner, tab-separated,
        sorted by repository, one a line.

        discovery prints what the lib/github and lib/github-health function it replaces prints:
        priorities the priorities feed's open and draft items that are not on hold, as compact JSON,
        sending --user as the user query parameter and trying the read up to --attempts times, --delay-secs
        apart (exit 3 when the feed answers with something other than the expected JSON);
        trusted-logins the JSON array of trusted logins: --owner, the repository's collaborators (asked
        of the cfwf MCP server, retried the same way), the trusted Apps (GitHub's Copilot reviewer and
        Advanced Security bots and the comma-separated --apps) and the comma-separated --whitelist, less
        --creator; github-incident the githubstatus.com
        incident a session would be stopped by (exit 0) or warned about (exit 3), judged by the
        --component, --serious-impact and --outage-status lists (lib/globals' lists by default), exit 4
        when there is none and 1 when the status cannot be read; github-gate reads and judges the status as
        github-incident does and prints oneshot's decision on one line: skip and the message for an incident a session
        would be stopped by, warn and the message for one it would only be warned about or for a status that cannot
        be read, and nothing when there is none (exit 3, refusing, for a --url that is not UTF-8 or holds a line
        break); work-items reads the priorities list on
        stdin and prints, for each item in order, its id, itemType, repository and priority as the shell's
        $(jq -r '.<field>') gives them, each ended by a NUL (exit 3, refusing, for a list the shell must read
        itself); work-list reads the priorities list on stdin and prints how many items it holds and, with
        --owner, the items of that owner's repositories as compact JSON on the next line (exit 3, refusing,
        for a list the shell must filter and count itself); item-gates reads the priorities list on stdin and
        prints, each ended by a NUL, how many --skip-repos entries are not owner/name, those entries, and for
        each item ok, bad-id, bad-type, bad-repo or skip-setting (exit 3, refusing, for a list the shell must
        check itself); standoff-candidates reads the open pull requests on stdin and prints, one a line, the
        numbers of those the Issue stand-off goes on to check: authored by --me, --creator or a --trusted login,
        and closing the --issue, or closing nothing from a branch named for it (exit 3, refusing, for a list the
        shell must read itself); pr-fields reads a pull request's JSON on stdin and prints its state, isDraft
        (false when missing), mergeStateStatus (UNKNOWN when missing), headRefName, title and headRefOid (each
        empty when missing) as the shell's $(jq -r) calls give them, then true or false for whether isCrossRepository
        is true, then the comments as compact JSON ([] when missing), then true or false for whether it is a
        same-repository depends/ or dependabot/ branch and whether a label name holds "dependencies" (any case),
        then true, false or empty for whether it is labelled Blocked, then true or false for whether autoMergeRequest
        is null and whether reviewDecision is REVIEW_REQUIRED or APPROVED, then baseRefName (empty when missing),
        then true or false for whether reviewDecision is CHANGES_REQUESTED, whether it is REVIEW_REQUIRED, whether
        mergeStateStatus is DIRTY or BEHIND and whether a changed file is the .deleteme.now placeholder, then true
        and the label names one per line (both empty when a label or its name is not plain text),
        each ended by a NUL (exit 3, refusing, for JSON the shell must read itself); pr-fields-for prints the same
        fields and then true or false for whether the pull request is assigned to someone other than --me, logins
        compared without regard to ASCII case (exit 3, refusing, for JSON or a login the shell must read itself);
        pr-standoff reads a pull request's JSON on stdin and prints on one line whether main stands off it:
        human-driven when --me authored none of its commits (by login, or by --email for a commit whose login has not
        resolved) and either --me or --creator opened it or a --trusted-users login other than --me committed to it,
        a same-repository depends/ or dependabot/ branch never being one, nor a "dependencies" label on one --me did
        not open; else assigned when it is assigned to someone other than --me, unless it is such a branch whose
        assignees, leaving out --me and --creator, are all --trusted-users people; authorship-unknown when jq would
        fail on its author or commits, or --trusted-users is not one JSON text; else none (exit 3, refusing, for JSON
        the shell must read itself);
        pr-ci-gate reads a pull request's JSON on stdin and prints on one line what main does about its CI checks:
        clear when none is pending; pending when one is and the clock in --state-file ("<head> <seconds>") for
        --head-sha has not reached --timeout-minutes, or there is no --head-sha; pending-restart when one is and the
        clock starts again at --now (the file is missing, empty, for another head commit or its time is not a number);
        timed-out when one is and --timeout-minutes have passed since the file's time;
        issue-fields reads an Issue's JSON on stdin and prints its state and title (empty when missing) as the shell's
        $(jq -r) calls give them, then true or false for whether it is assigned to someone other than --me, as the
        stand-off's jq -e test decides it (empty without --me), each ended by a NUL (exit 3, refusing, for JSON or a
        login the shell must read itself); issue-standoff reads an Issue's JSON on stdin and prints on one line
        whether main stands off it: assigned when it is assigned to someone other than --me, as the stand-off's
        jq -e test decides it, else none (exit 3, refusing, for JSON issue-fields refuses); queued-items reads the
        priorities list on stdin and prints, one a line, the itemType, id and whether it is on hold (true or false),
        tab-separated, of each item in --repo, in order (exit 3, refusing, for a list the shell must read itself);
        board-approved-items and
        board-item-statuses read one page of the Workflow board's items listing on stdin and print whether another
        page follows and its cursor, as the shell's head -1 and tail -1 of its jq pagination read give them, then
        (board-item-statuses) empty or listed, then each Issue's owner/repo/number with a field holding the
        --option-id option, or each item's owner/repo/number and Status option id, tab-separated, one a line;
        board-item-card reads an Issue's or pull request's project cards on stdin and prints present, absent or
        unknown for the --project-id board, then the card's Status option id, one a line; board-response-field
        reads the response of the gh call a board write makes and prints the --field (the item's node_id, the board
        item id addProjectV2ItemById gave, or the card's Status option id) as gh's --jq filter prints it;
        board-setup-issue reads gh issue list's open issues and prints the number of the first titled --title;
        board-collaborator-lookup reads the trusted logins and prints how many to invite, then the batched user-node
        lookup query for them; board-collaborator-invite reads that query's response and prints the
        updateProjectV2Collaborators request for the --count logins with a node id on the --project-id board,
        or nothing when none has one; github-response-field reads the response of a gh call outside the board and
        prints the --field (the repository's allow_auto_merge // false, whether the pull request's
        autoMergeRequest is set, or an Issue's body and comment bodies) as gh's --jq filter prints it;
        github-response-names reads a pull request and prints the --field list, its label names, one a line, as
        gh's --jq filter (.labels // [])[] | .name prints them;
        feed-response-field reads a NuGet feed response of the self-install and prints the --field (the newest
        version of the channel in the version index, the registration leaf's catalog entry URL, or the catalog
        entry's SHA-512 package hash) as the self-install's jq filter prints it;
        project-status-field reads a Workflow board's project node, its board shape or a single-select field and
        prints the --field (the board shape, whether the board is converted, a field's id and the rest of the
        reads lib/project-status takes) as lib/project-status's jq prints it;
        project-status-conversion reads what the Workflow board conversion's jq reads (a GraphQL response, the
        Status option list, the item rows or a request's values joined by the unit separator) and prints the
        --field (an error check, a node, a page's rows, the item writes, a request body and the rest) as
        lib/project-status's jq prints it;
        issue-number-by-title reads gh issue list's issues and prints the number of the first titled --title, as
        board-setup-issue does (each exit 3, refusing, for a response the shell must read itself; the board and
        GitHub response reads read the response as jq 1.8.2 or gh decodes it, and are the shell's only reader
        of it, so for them a refusal is a failed read; the gh-backed reads refuse a response that is not UTF-8;
        the feed and project status reads read their input as jq 1.8.2 does and exit 3 exactly where jq fails,
        refusing only request values that cannot have arrived intact).

        predicate runs one of the lib/github-status predicates and reads over the pull request or Issue
        JSON on stdin, exactly as the shell function of the same name does: pr-has-placeholder-file,
        pr-has-only-passed-checks, pr-is-terminal [--review-pipeline-finished <json>],
        pr-has-failed-required-check, pr-has-failed-check-of-unknown-requiredness,
        pr-has-pending-ci-checks, pr-has-unaddressed-review-request, pr-needs-review-approval,
        issue-has-plan-comment, issue-has-human-plan-approval [--me <login>] [--trusted-file <file>],
        commits-have-author-identity [--me <login>] [--email <email>] and labels-include-blocked print true
        (exit 0) or false (exit 3); pr-latest-trusted-comment-timestamp and
        pr-unaddressed-trusted-comments [--trusted-file <file>] [--review-comments-file <file>]
        [--issue-comments-file <file>] [--exclude-login <login>] (the second also [--last-seen <time>]
        --per-comment-max <n>) print the newest trusted activity time and the unaddressed trusted
        comments; pr-annotate-required-checks [--required-file <file>] [--base-requires-checks <value>]
        prints the JSON with each check's isRequired set; pr-env-block-image-sha and
        pr-lowest-closing-issue --repo <owner/repo> print what they find, or exit 3 when there is none.

        checks required-check-names and has-running-check-runs ask the cfwf MCP server what
        fetch_pr_required_check_names and head_commit_has_running_check_runs in lib/github read with gh:
        required-check-names prints the names of the checks GitHub requires for merging the pull request,
        unique and sorted, as one line of JSON (exit 1 when the read fails or the pull request has more
        than 100 checks); has-running-check-runs exits 0 when a check run on the commit is still running,
        1 when none is and 2 when the lookup fails or --repo or --sha is empty. Both exit 3, refusing, when
        the server is older than the read needs (pr_view's checks carry no required flag, or it does not
        list commit_check_runs), so the shell answers instead. stale-workflow asks pr_checks about the
        checks GitHub requires for merging the pull request and prints, on one line, how many have not
        reported on its head commit, how many have and how many check runs on it are still running
        (exit 1 when the read fails).

        Exit codes: 0 printed; 1 the fingerprint could not be computed, the read failed or the predicate's
        input is not what jq could read; 2 a usage error; 3 as discovery, predicate and checks describe; 4
        as discovery describes.
        """;

    private static readonly Encoding Utf8 = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: false
    );

    private readonly DiscoveryCommandRunner _discovery;
    private readonly IFileContentReader _files;
    private readonly IFingerprintCalculator _fingerprints;
    private readonly IGitHubReader _github;

    public CommandRunner(
        IFingerprintCalculator fingerprints,
        IFileContentReader files,
        IGitHubReader github,
        DiscoveryCommandRunner discovery
    )
    {
        this._fingerprints = fingerprints;
        this._files = files;
        this._github = github;
        this._discovery = discovery;
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        Stream input,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        if (args.Count == 1 && IsHelp(args[0]))
        {
            await output.WriteLineAsync(USAGE.AsMemory(), cancellationToken);

            return ExitCodes.Success;
        }

        if (args.Count > 0 && StringComparer.Ordinal.Equals(x: args[0], y: GitHubCommandParser.Verb))
        {
            return await this.RunGitHubAsync(
                args: args,
                output: output,
                error: error,
                cancellationToken: cancellationToken
            );
        }

        if (args.Count > 0 && StringComparer.Ordinal.Equals(x: args[0], y: DiscoveryCommandParser.Verb))
        {
            return await this.RunDiscoveryAsync(
                args: args,
                input: input,
                output: output,
                error: error,
                cancellationToken: cancellationToken
            );
        }

        if (ChecksReadCommandParser.IsRead(args))
        {
            return await this.RunChecksReadAsync(
                args: args,
                output: output,
                error: error,
                cancellationToken: cancellationToken
            );
        }

        if (args.Count > 0 && StringComparer.Ordinal.Equals(x: args[0], y: PredicateCommandParser.Verb))
        {
            return await this.RunPredicateAsync(
                args: args,
                input: input,
                output: output,
                error: error,
                cancellationToken: cancellationToken
            );
        }

        return await this.RunFingerprintAsync(
            args: args,
            input: input,
            output: output,
            error: error,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<int> RunFingerprintAsync(
        IReadOnlyList<string> args,
        Stream input,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        FingerprintCommand? command = FingerprintCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            return await UsageAsync(error: error, problem: problem, cancellationToken: cancellationToken);
        }

        try
        {
            string fingerprint = await this.FingerprintAsync(
                command: command,
                input: input,
                cancellationToken: cancellationToken
            );
            await output.WriteAsync(fingerprint.AsMemory(), cancellationToken);
            await output.FlushAsync(cancellationToken);

            return ExitCodes.Success;
        }
        catch (FingerprintException exception)
        {
            return await FailAsync(error: error, message: exception.Message, cancellationToken: cancellationToken);
        }
        catch (IOException exception)
        {
            return await FailAsync(error: error, message: exception.Message, cancellationToken: cancellationToken);
        }
        catch (UnauthorizedAccessException exception)
        {
            return await FailAsync(error: error, message: exception.Message, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
    }

    private async ValueTask<int> RunGitHubAsync(
        IReadOnlyList<string> args,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        GitHubCommand? command = GitHubCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            return await UsageAsync(error: error, problem: problem, cancellationToken: cancellationToken);
        }

        try
        {
            string printed = await this.ReadGitHubAsync(command: command, cancellationToken: cancellationToken);
            await output.WriteAsync(printed.AsMemory(), cancellationToken);
            await output.FlushAsync(cancellationToken);

            return ExitCodes.Success;
        }
        catch (GitHubReadException exception)
        {
            return await FailAsync(error: error, message: exception.Message, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
    }

    private async ValueTask<int> RunDiscoveryAsync(
        IReadOnlyList<string> args,
        Stream input,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        DiscoveryCommand? command = DiscoveryCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            return await UsageAsync(error: error, problem: problem, cancellationToken: cancellationToken);
        }

        try
        {
            DiscoveryOutcome outcome = await this.DiscoverAsync(
                command: command,
                input: input,
                cancellationToken: cancellationToken
            );
            await output.WriteAsync(outcome.Printed.AsMemory(), cancellationToken);
            await output.FlushAsync(cancellationToken);

            if (outcome.Problem is not null)
            {
                await error.WriteLineAsync($"{PROGRAM}: {outcome.Problem}".AsMemory(), cancellationToken);
            }

            return outcome.ExitCode;
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
    }

    // work-items, work-list, item-gates, queued-items and standoff-candidates read their list, pr-fields, pr-fields-for,
    // pr-standoff and pr-ci-gate its pull request, issue-fields and issue-standoff its Issue and the board reads the
    // GitHub response, on stdin; every other read ignores it
    private async ValueTask<DiscoveryOutcome> DiscoverAsync(
        DiscoveryCommand command,
        Stream input,
        CancellationToken cancellationToken
    )
    {
        if (!ReadsStdin(command.Read))
        {
            return await this._discovery.RunAsync(command: command, cancellationToken: cancellationToken);
        }

        byte[] bytes = await ReadAllBytesAsync(input: input, cancellationToken: cancellationToken);

        if (IsGhRead(command.Read) && !JqUtf8.IsValid(bytes))
        {
            return new(
                ExitCode: ExitCodes.Unparseable,
                Printed: string.Empty,
                Problem: "refusing the GitHub response, which is not UTF-8: gh fails on such a response"
            );
        }

        // Decoded as jq decodes bytes, so U+FFFD stands where jq puts one (slice 72 of ~95)
        string items = JqUtf8.Decode(bytes);

        return command.Read switch
        {
            DiscoveryRead.WORK_ITEMS => DiscoveryCommandRunner.WorkItems(items),
            DiscoveryRead.WORK_LIST => DiscoveryCommandRunner.WorkList(items: items, owner: command.Owner),
            DiscoveryRead.ITEM_GATES => DiscoveryCommandRunner.ItemGates(items: items, skipRepos: command.SkipRepos),
            DiscoveryRead.PR_FIELDS => DiscoveryCommandRunner.PrFields(items),
            DiscoveryRead.PR_FIELDS_FOR => DiscoveryCommandRunner.PrFields(pr: items, me: command.User),
            DiscoveryRead.PR_STANDOFF => PrStandOff(command: command, bytes: bytes, pr: items),
            DiscoveryRead.PR_CI_GATE => PrCiGate(command: command, bytes: bytes),
            DiscoveryRead.ISSUE_FIELDS => DiscoveryCommandRunner.IssueFields(issue: items, me: command.User),
            DiscoveryRead.ISSUE_STANDOFF => IssueStandOff(command: command, issue: items),
            DiscoveryRead.QUEUED_ITEMS => DiscoveryCommandRunner.QueuedItems(
                items: items,
                repository: command.Repository
            ),
            DiscoveryRead.BOARD_APPROVED_ITEMS or DiscoveryRead.BOARD_ITEM_STATUSES or DiscoveryRead.BOARD_ITEM_CARD =>
                DiscoveryCommandRunner.BoardRead(read: command.Read, response: items, boardId: command.BoardId),
            DiscoveryRead.BOARD_RESPONSE_FIELD
            or DiscoveryRead.BOARD_SETUP_ISSUE
            or DiscoveryRead.BOARD_COLLABORATOR_LOOKUP
            or DiscoveryRead.BOARD_COLLABORATOR_INVITE
            or DiscoveryRead.GITHUB_RESPONSE_FIELD
            or DiscoveryRead.GITHUB_RESPONSE_NAMES
            or DiscoveryRead.FEED_RESPONSE_FIELD
            or DiscoveryRead.PROJECT_STATUS_FIELD
            or DiscoveryRead.PROJECT_STATUS_CONVERSION
            or DiscoveryRead.ISSUE_NUMBER_BY_TITLE => DiscoveryCommandRunner.BoardWriteRead(
                command: command,
                response: items
            ),
            _ => DiscoveryCommandRunner.StandOffCandidates(
                prs: items,
                request: command.StandOff
                    ?? throw new ArgumentException(
                        message: "standoff-candidates needs its request",
                        paramName: nameof(command)
                    )
            ),
        };
    }

    // issue-standoff: the Issue as jq reads it, for the login the parser required
    private static DiscoveryOutcome IssueStandOff(DiscoveryCommand command, string issue)
    {
        return DiscoveryCommandRunner.IssueStandOff(
            issue: issue,
            me: command.User
                ?? throw new ArgumentException(message: "issue-standoff needs --me", paramName: nameof(command))
        );
    }

    // pr-ci-gate: the pull request as the pr-has-pending-ci-checks predicate reads it
    private static DiscoveryOutcome PrCiGate(DiscoveryCommand command, byte[] bytes)
    {
        return DiscoveryCommandRunner.PrCiGate(
            pr: Utf8.GetString(bytes),
            request: command.PrCiGate
                ?? throw new ArgumentException(message: "pr-ci-gate needs its request", paramName: nameof(command))
        );
    }

    // pr-standoff: the pull request as jq reads it (<pr>) and as the commits-have-author-identity predicate reads it
    private static DiscoveryOutcome PrStandOff(DiscoveryCommand command, byte[] bytes, string pr)
    {
        return DiscoveryCommandRunner.PrStandOff(
            pr: pr,
            commitsText: Utf8.GetString(bytes),
            request: command.PrStandOff
                ?? throw new ArgumentException(message: "pr-standoff needs its request", paramName: nameof(command))
        );
    }

    // The discovery reads that read their input on stdin
    // The reads of what gh's --jq filter prints (BoardWrites.ResponseField, BoardWrites.SetupIssueNumber,
    // GitHubResponses.ResponseField), whose responses gh reads itself
    private static bool IsGhRead(DiscoveryRead read)
    {
        return read
            is DiscoveryRead.BOARD_RESPONSE_FIELD
                or DiscoveryRead.BOARD_SETUP_ISSUE
                or DiscoveryRead.ISSUE_NUMBER_BY_TITLE
                or DiscoveryRead.GITHUB_RESPONSE_FIELD;
    }

    private static bool ReadsStdin(DiscoveryRead read)
    {
        return read
            is DiscoveryRead.WORK_ITEMS
                or DiscoveryRead.WORK_LIST
                or DiscoveryRead.ITEM_GATES
                or DiscoveryRead.STANDOFF_CANDIDATES
                or DiscoveryRead.PR_FIELDS
                or DiscoveryRead.PR_FIELDS_FOR
                or DiscoveryRead.PR_STANDOFF
                or DiscoveryRead.PR_CI_GATE
                or DiscoveryRead.ISSUE_FIELDS
                or DiscoveryRead.ISSUE_STANDOFF
                or DiscoveryRead.QUEUED_ITEMS
                or DiscoveryRead.BOARD_APPROVED_ITEMS
                or DiscoveryRead.BOARD_ITEM_STATUSES
                or DiscoveryRead.BOARD_ITEM_CARD
                or DiscoveryRead.BOARD_RESPONSE_FIELD
                or DiscoveryRead.BOARD_SETUP_ISSUE
                or DiscoveryRead.BOARD_COLLABORATOR_LOOKUP
                or DiscoveryRead.BOARD_COLLABORATOR_INVITE
                or DiscoveryRead.GITHUB_RESPONSE_FIELD
                or DiscoveryRead.GITHUB_RESPONSE_NAMES
                or DiscoveryRead.FEED_RESPONSE_FIELD
                or DiscoveryRead.PROJECT_STATUS_FIELD
                or DiscoveryRead.PROJECT_STATUS_CONVERSION
                or DiscoveryRead.ISSUE_NUMBER_BY_TITLE;
    }

    private ValueTask<int> RunChecksReadAsync(
        IReadOnlyList<string> args,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        ChecksReadCommand? command = ChecksReadCommandParser.Parse(args: args, error: out string problem);

        return command is null
            ? UsageAsync(error: error, problem: problem, cancellationToken: cancellationToken)
            : new ChecksReadCommandRunner(this._github).RunAsync(
                command: command,
                output: output,
                error: error,
                cancellationToken: cancellationToken
            );
    }

    private async ValueTask<int> RunPredicateAsync(
        IReadOnlyList<string> args,
        Stream input,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        PredicateCommand? command = PredicateCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            return await UsageAsync(error: error, problem: problem, cancellationToken: cancellationToken);
        }

        try
        {
            string json = await ReadAllAsync(input: input, cancellationToken: cancellationToken);
            PredicateOutcome outcome = await new PredicateCommandRunner(this._files).RunAsync(
                command: command,
                input: json,
                cancellationToken: cancellationToken
            );
            await output.WriteAsync(outcome.Printed.AsMemory(), cancellationToken);
            await output.FlushAsync(cancellationToken);

            if (outcome.Problem is not null)
            {
                await error.WriteLineAsync($"{PROGRAM}: {outcome.Problem}".AsMemory(), cancellationToken);
            }

            return outcome.ExitCode;
        }
        catch (IOException exception)
        {
            return await FailAsync(error: error, message: exception.Message, cancellationToken: cancellationToken);
        }
        catch (UnauthorizedAccessException exception)
        {
            return await FailAsync(error: error, message: exception.Message, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
    }

    // Each prints what the gh call it replaces prints: gh's --jq output ends every value with a newline
    private ValueTask<string> ReadGitHubAsync(GitHubCommand command, CancellationToken cancellationToken)
    {
        return command.Read switch
        {
            GitHubRead.BRANCH_REQUIRES_STATUS_CHECKS => this.BranchRequiresStatusChecksAsync(
                command: command,
                cancellationToken: cancellationToken
            ),
            GitHubRead.OWN_OPEN_PULL_REQUESTS => this.OwnOpenPullRequestsAsync(
                command: command,
                cancellationToken: cancellationToken
            ),
            GitHubRead.CURRENT_LOGIN => this.CurrentLoginAsync(cancellationToken),
            GitHubRead.OPEN_PULL_REQUESTS_WITH_CLOSING_ISSUES => this.OpenPullRequestsWithClosingIssuesAsync(
                command: command,
                cancellationToken: cancellationToken
            ),
            GitHubRead.PULL_REQUEST_COMMIT_AUTHORS => this.PullRequestCommitAuthorsAsync(
                command: command,
                cancellationToken: cancellationToken
            ),
            GitHubRead.BRANCH_BEHIND_BY => this.BranchBehindByAsync(
                command: command,
                cancellationToken: cancellationToken
            ),
            GitHubRead.PULL_REQUEST_REVIEW_COMMENTS or GitHubRead.PULL_REQUEST_ISSUE_COMMENTS =>
                this.PullRequestCommentsAsync(command: command, cancellationToken: cancellationToken),
            GitHubRead.PULL_REQUEST_CLOSING_ISSUES => this.PullRequestClosingIssuesAsync(
                command: command,
                cancellationToken: cancellationToken
            ),
            GitHubRead.CLOSING_ISSUE_LABELS => this.ClosingIssueLabelsAsync(
                command: command,
                cancellationToken: cancellationToken
            ),
            GitHubRead.REPOSITORY_INVITATIONS => this.RepositoryInvitationsAsync(
                command: command,
                cancellationToken: cancellationToken
            ),
            _ => this.OpenPullRequestsOnHeadAsync(command: command, cancellationToken: cancellationToken),
        };
    }

    private async ValueTask<string> BranchRequiresStatusChecksAsync(
        GitHubCommand command,
        CancellationToken cancellationToken
    )
    {
        bool required = await this._github.BranchRequiresStatusChecksAsync(
            repository: command.Repository,
            branch: command.Name,
            cancellationToken: cancellationToken
        );

        return required ? "true\n" : "false\n";
    }

    private async ValueTask<string> OwnOpenPullRequestsAsync(GitHubCommand command, CancellationToken cancellationToken)
    {
        IReadOnlyList<int> numbers = await this._github.OwnOpenPullRequestsAsync(
            repository: command.Repository,
            me: command.Name,
            creator: command.Creator ?? string.Empty,
            includeBlocked: command.IncludeBlocked,
            cancellationToken: cancellationToken
        );

        return string.Concat(numbers.Select(Line));
    }

    private async ValueTask<string> OpenPullRequestsOnHeadAsync(
        GitHubCommand command,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<int> numbers = await this._github.OpenPullRequestsOnHeadAsync(
            repository: command.Repository,
            head: command.Name,
            cancellationToken: cancellationToken
        );

        return command.Read == GitHubRead.OPEN_PULL_REQUEST_COUNT
            ? Line(numbers.Count)
            : string.Concat(numbers.Select(Line));
    }

    private async ValueTask<string> RepositoryInvitationsAsync(
        GitHubCommand command,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<RepositoryInvitation> invitations = await this._github.RepositoryInvitationsAsync(
            owner: command.Name,
            cancellationToken: cancellationToken
        );

        return string.Concat(
            invitations.Select(invitation =>
                invitation.Id + "\t" + invitation.Repository + "\t" + (invitation.Expired ? "true" : "false") + "\n"
            )
        );
    }

    private async ValueTask<string> CurrentLoginAsync(CancellationToken cancellationToken)
    {
        string login = await this._github.CurrentLoginAsync(cancellationToken);

        return login + "\n";
    }

    private async ValueTask<string> OpenPullRequestsWithClosingIssuesAsync(
        GitHubCommand command,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<OpenPullRequestReferences> pullRequests =
            await this._github.OpenPullRequestsWithClosingIssuesAsync(
                repository: command.Repository,
                cancellationToken: cancellationToken
            );

        return GitHubJsonOutput.OpenPullRequests(pullRequests);
    }

    private async ValueTask<string> PullRequestCommitAuthorsAsync(
        GitHubCommand command,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<PullRequestCommit> commits = await this._github.PullRequestCommitsAsync(
            repository: command.Repository,
            pullRequest: command.PullRequest,
            cancellationToken: cancellationToken
        );

        return GitHubJsonOutput.Commits(commits);
    }

    private async ValueTask<string> BranchBehindByAsync(GitHubCommand command, CancellationToken cancellationToken)
    {
        int behindBy = await this._github.BranchBehindByAsync(
            repository: command.Repository,
            baseBranch: command.Base ?? string.Empty,
            headBranch: command.Name,
            cancellationToken: cancellationToken
        );

        return Line(behindBy);
    }

    private async ValueTask<string> PullRequestCommentsAsync(GitHubCommand command, CancellationToken cancellationToken)
    {
        PullRequestComments comments = await this._github.PullRequestCommentsAsync(
            repository: command.Repository,
            pullRequest: command.PullRequest,
            cancellationToken: cancellationToken
        );

        return command.Read == GitHubRead.PULL_REQUEST_REVIEW_COMMENTS
            ? GitHubJsonOutput.ReviewComments(comments.ReviewComments)
            : GitHubJsonOutput.IssueComments(comments.Comments);
    }

    private async ValueTask<string> PullRequestClosingIssuesAsync(
        GitHubCommand command,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<int> issues = await this._github.PullRequestClosingIssuesAsync(
            repository: command.Repository,
            pullRequest: command.PullRequest,
            cancellationToken: cancellationToken
        );

        return string.Concat(issues.Select(Line));
    }

    // Sorted and unique as jq's unique leaves the shell version's list: by code point
    private async ValueTask<string> ClosingIssueLabelsAsync(GitHubCommand command, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> labels = await this._github.ClosingIssueLabelsAsync(
            repository: command.Repository,
            pullRequest: command.PullRequest,
            cancellationToken: cancellationToken
        );

        return string.Concat(
            labels.Distinct(StringComparer.Ordinal).Order(JqStringComparer.Instance).Select(label => label + "\n")
        );
    }

    private static string Line(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture) + "\n";
    }

    private async ValueTask<string> FingerprintAsync(
        FingerprintCommand command,
        Stream input,
        CancellationToken cancellationToken
    )
    {
        string? trusted = await this.ReadOptionalAsync(path: command.TrustedFile, cancellationToken: cancellationToken);
        string json = await ReadAllAsync(input: input, cancellationToken: cancellationToken);

        if (command.Kind == FingerprintKind.ISSUE)
        {
            return this._fingerprints.Issue(
                issueJson: json,
                trustedLoginsJson: trusted,
                planApproved: command.PlanApproved,
                schemaVersion: command.SchemaVersion
            );
        }

        string? reviewComments = await this.ReadOptionalAsync(
            path: command.ReviewCommentsFile,
            cancellationToken: cancellationToken
        );

        return this._fingerprints.PullRequest(
            pullRequestJson: json,
            trustedLoginsJson: trusted,
            reviewCommentsJson: reviewComments,
            schemaVersion: command.SchemaVersion
        );
    }

    private async ValueTask<string?> ReadOptionalAsync(string? path, CancellationToken cancellationToken)
    {
        return path is null
            ? null
            : await this._files.ReadAllTextAsync(path: path, cancellationToken: cancellationToken);
    }

    private static async ValueTask<string> ReadAllAsync(Stream input, CancellationToken cancellationToken)
    {
        return Utf8.GetString(await ReadAllBytesAsync(input: input, cancellationToken: cancellationToken));
    }

    private static async ValueTask<byte[]> ReadAllBytesAsync(Stream input, CancellationToken cancellationToken)
    {
        using MemoryStream buffer = new();
        await input.CopyToAsync(destination: buffer, cancellationToken: cancellationToken);

        return buffer.ToArray();
    }

    private static bool IsHelp(string argument)
    {
        return StringComparer.Ordinal.Equals(x: argument, y: "--help")
            || StringComparer.Ordinal.Equals(x: argument, y: "-h");
    }

    private static async ValueTask<int> UsageAsync(
        TextWriter error,
        string problem,
        CancellationToken cancellationToken
    )
    {
        await error.WriteLineAsync($"{PROGRAM}: {problem}".AsMemory(), cancellationToken);
        await error.WriteLineAsync(USAGE.AsMemory(), cancellationToken);

        return ExitCodes.Usage;
    }

    private static async ValueTask<int> FailAsync(TextWriter error, string message, CancellationToken cancellationToken)
    {
        await error.WriteLineAsync($"{PROGRAM}: {message}".AsMemory(), cancellationToken);

        return ExitCodes.Failure;
    }
}
