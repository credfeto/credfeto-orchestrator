using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// credfeto-orchestrator state ...: answers a read-only lib/state query from the same state file, printing what the
// shell function prints (or leaves in its global), byte for byte, and exiting with the status it returns; or writes a
// state file as its lib/state function writes it, printing nothing
public sealed class StateCommandRunner
{
    public const int Usage = 2;

    // The query cannot be answered exactly as bash would answer it, so lib/state answers it in bash
    public const int Refused = 3;

    // The answer, or the state file, could not be written
    public const int Failed = 125;

    // Stopped by SIGINT or SIGTERM
    public const int Cancelled = 130;

    private const string PROGRAM = "credfeto-orchestrator";

    // What starts each warning line of a query's answer
    internal const string WARNING_PREFIX = PROGRAM + ": state: ";

    private const string USAGE = """
        Usage: credfeto-orchestrator state infra-failures|invocations --session-dir <dir> --type <type> --id <id>
                   [--ctype <locale> --collate <locale>]
               credfeto-orchestrator state last-diagnostic --session-dir <dir> --type <type> --id <id>
               credfeto-orchestrator state env-unblock-attempts --session-dir <dir> --id <id>
                   [--ctype <locale> --collate <locale>]
               credfeto-orchestrator state marker --session-dir <dir> --type <type> --id <id> --kind <kind>
               credfeto-orchestrator state precheck-result --session-dir <dir> --key <key> --sha <sha>
                   [--ctype <locale> --collate <locale>]
               credfeto-orchestrator state pull-duration-baseline --state-dir <dir> --owner <owner> --min-samples <n>
               credfeto-orchestrator state rate-limit --state-dir <dir> --owner <owner>
                   [--ctype <locale> --collate <locale>]
               credfeto-orchestrator state session-denials-summary --file <file>
               credfeto-orchestrator state save-infra-failures --session-dir <dir> --type <type> --id <id>
                   --count <n>
               credfeto-orchestrator state save-invocations --session-dir <dir> --type <type> --id <id> --total <n>
                   --idle <n>
               credfeto-orchestrator state save-env-unblock-attempts --session-dir <dir> --id <id> --total <n>
               credfeto-orchestrator state save-rate-limit --state-dir <dir> --owner <owner> --reset <unix time>
               credfeto-orchestrator state save-precheck-result --session-dir <dir> --key <key> --sha <sha>
                   --status <status>
               credfeto-orchestrator state save-last-diagnostic --session-dir <dir> --type <type> --id <id> < text
               credfeto-orchestrator state mark|clear --session-dir <dir> --type <type> --id <id> --kind <kind>
               credfeto-orchestrator state clear-rate-limit --state-dir <dir> --owner <owner>
               credfeto-orchestrator state record-pull-duration --state-dir <dir> --owner <owner> --duration <n>
                   --history-size <n>
               credfeto-orchestrator state append-session-denials --state-dir <dir> --owner <owner> --day <day>
                   --time <timestamp> --repo <repo> --type <type> --id <id> --denials <n> --stalled <flag>
                   --quit <flag> --commands <names>
               credfeto-orchestrator state record-preflight-failure --session-dir <dir> --type <type> --id <id>
                   --image <sha> --head <sha>
               credfeto-orchestrator state digest-due --state-dir <dir> --owner <owner> --today <day>
                   --retention-days <n> [--ctype <locale> --collate <locale>]
               credfeto-orchestrator state prune-session-denials --state-dir <dir> --owner <owner> --today <day>
                   --retention-days <n>
               credfeto-orchestrator state save-digest-marker --state-dir <dir> --owner <owner> --day <day>
               credfeto-orchestrator state ensure-item-dir --dir <dir>
               credfeto-orchestrator state link-pivot-dir --issue-dir <dir> --pr-dir <path> --activity <path>
               credfeto-orchestrator state project-cache --session-dir <dir> --repo <owner/repo>
                   --cache-version <version> --ttl <seconds> --now <unix time>
               credfeto-orchestrator state save-project-cache --session-dir <dir> --repo <owner/repo>
                   --project-id <id> --status-field-id <id> --cache-version <version> --cached-at <unix time>
                   < "<name>\t<id>" lines

        Each query reads the state file its lib/state function reads (--session-dir is SESSION_BASE_DIR, --state-dir
        ORCHESTRATOR_STATE_DIR) and prints what the function prints, or leaves in its global: infra-failures
        load_infra_failure_count, invocations (--type PullRequest or Issue) load_pr_invocation_counts or
        load_issue_invocation_counts as "<total> <idle>", env-unblock-attempts load_env_unblock_attempts, marker
        (--kind plan-block, blocked-replan, background-stall or runaway-blocked) issue_plan_block_marked,
        issue_blocked_replan_marked, background_stall_marked or runaway_blocked_marked, last-diagnostic
        load_last_diagnostic, precheck-result load_precheck_result, pull-duration-baseline pull_duration_baseline,
        rate-limit is_owner_rate_limited and session-denials-summary summarise_session_denials_day. infra-failures,
        invocations, env-unblock-attempts and rate-limit answer every file: --ctype and --collate are the caller's
        effective LC_CTYPE and LC_COLLATE (${LC_ALL:-${LC_CTYPE:-${LANG:-}}} and the same for LC_COLLATE), which
        decide what [0-9] takes; NUL bytes are dropped with a warning, as $(...) drops them, and a file that cannot be
        read is what cat prints for it, nothing (rate-limit: not rate-limited, as cat failed). A rate-limit reset that
        [ cannot read as a number (a non-ASCII digit, or past 2^63-1) is rate-limited, as bash's failed test takes it.
        last-diagnostic prints the file with its NUL bytes dropped (with the same warning), nothing when it cannot be
        read or is not a regular file; precheck-result reads the two lines as read -r does in --ctype's locale (NUL
        bytes dropped, but in a UTF-8 locale one right after a character's lead byte ends the line's text; a file whose
        answer depends on that is refused without --ctype);
        pull-duration-baseline takes the lines grep -E '^[0-9]+$' prints (ASCII digits in every locale; none from the
        96 KiB read that holds the first NUL byte on, or from a file with a hole) and --min-samples as [ -ge ] reads
        it: one it cannot read as a number gives no baseline.

        Each save- command writes the file its lib/state function writes, with the same bytes, and leaves it with the
        mode, owner and group that function's write leaves: save-infra-failures save_infra_failure_count,
        save-invocations save_pr_invocation_counts or save_issue_invocation_counts, save-env-unblock-attempts
        save_env_unblock_attempts, save-rate-limit save_rate_limit, save-precheck-result save_precheck_result and
        save-last-diagnostic save_last_diagnostic, whose text is stdin up to the newline a here-string ends it with.
        The file is replaced by renaming a complete copy over it, so it is never seen half written.

        mark (--kind runaway-blocked, env-unblock-cap-notified, plan-block, blocked-replan or background-stall)
        touches the marker as mark_capped_block_for_forgiveness, mark_env_unblock_cap_notified, mark_issue_plan_block,
        mark_issue_blocked_replan and mark_background_stall do; clear (--kind infra-failures, preflight-failure,
        runaway-blocked, env-unblocks, env-unblock-cap-notified, plan-block, blocked-replan, background-stall,
        last-diagnostic, blocked, closed-takeover-checked or closed-pr-tagged) and clear-rate-limit remove the file as
        rm -f does; record-pull-duration writes record_pull_duration's history, append-session-denials appends
        append_session_denials_line's line, and record-preflight-failure updates record_preflight_failure's record and
        prints "<image> <failures>" as it does.

        digest-due prints daily_digest_first_due_day's answer from the digest marker (nothing, or the first day the
        daily digest is due for and, when the retention period moved it forward, "catch-up <marker date>"), or exits 1
        when date cannot work out the day before --today; it reads the marker's first line as read -r does (the blanks
        at either end dropped), tests its shape with [[ =~ ]] and compares it with [[ < ]] (strcoll) in the caller's
        locale (--ctype and --collate as for the counters; without them a marker read differently by locale is
        refused, and with a locale the tool does not know one with a non-ASCII first line), and works out the days as
        GNU date 9.12 and glibc 2.44 do in the time zone TZ and TZDIR give: a zone file, /etc/localtime when TZ is
        unset, UTC when it is empty or names nothing, or a POSIX TZ string, with a day whose midnight the zone skips
        failing as date fails on it and a result on one moved as mktime moves it. save-digest-marker writes
        save_daily_digest_marker's marker and prune-session-denials removes the files prune_session_denials_files
        removes, its cutoff worked out the same way, but only in a TZ that names a zone file and for a midnight it
        keeps.

        ensure-item-dir makes the directory, as mkdir -p does, and restricts it and its parent to the owner, as
        ensure_item_state_dir does; link-pivot-dir takes link_pivot_pr_item_dir's steps: the Issue's directory made
        the same way, the activity path touched (the Issue's directory itself, or a file in it), and the PR's path,
        unless it is a link, something other than a directory or a directory that is not empty, made a relative link
        to the Issue's directory; it prints "kept" when it kept the PR's own directory.

        project-cache answers load_project_cache from lib/workflow-board's project-cache.json, whatever the file holds,
        as the function's jq and bash would, with --ttl and --now the TTL and the clock as bash's arithmetic evaluated
        them (integers as bash prints them): on a hit (0) an empty line, the project id and the Status field id (each
        on a line, every backslash doubled and every newline written \n, as printf %b gives them back), then the name
        and the id of each option the function's read loop assigns, in its order and repeats included, each on a line
        of its own; a miss (1) prints nothing. save-project-cache writes save_project_cache's file, the bytes jq -n
        writes, with the options from stdin in the order given.

        Exit codes: 0 or 1 the answer, 0 written; 4 (rate-limit) not rate-limited and the file is stale, so the caller
        removes it; 2 a usage error; 3 the query cannot be answered exactly as bash would (an argument that is not
        UTF-8, a file that cannot be read or holds a NUL byte, or text bash reads by the locale's rules, which for
        infra-failures, invocations, env-unblock-attempts and rate-limit is only non-ASCII text in a locale the tool
        does not know or with no --ctype and --collate, and for precheck-result only a record read differently in C
        and UTF-8 locales without a --ctype it knows; the marker, last-diagnostic, pull-duration-baseline and
        project-cache reads refuse only an argument that is not UTF-8), so lib/state answers it, or a write
        a rename would leave differently from bash's (no directory yet, a link, a directory, a
        file with more than one link or that cannot be written, another owner or group, or a part of the file name
        holding a slash), or a marker, removal or append the shell command would make differently, so lib/state
        writes it, or a digest-due --today that is not shaped as date +%Y-%m-%d prints it, a day count that is not
        a plain number or a TZ rule whose month glibc reads out of bounds (M0, or M13 and above), or a prune
        cutoff date would reject or move (not a real date, a year outside 1000-9999, a midnight the time zone skips,
        a TZ naming no zone file), or a directory step mkdir -p,
        chmod, touch or find would take differently (a link on the way, a parent not there yet, another owner, a
        directory it cannot read); 125 the answer or the file could not be written, and a file is as it was, apart
        from an append, a prune or a directory step that stopped part-way, which bash can take again.
        """;

    private const string TIME_ZONE = "TZ";
    private const string TIME_ZONE_DIRECTORY = "TZDIR";

    private readonly Func<string, string?> _environment;
    private readonly Func<Stream> _input;
    private readonly StateQueries _queries;

    public StateCommandRunner(StateQueries queries)
        : this(queries: queries, input: () => Stream.Null) { }

    // input opens what save-last-diagnostic reads its text from, and save-project-cache its option lines
    public StateCommandRunner(StateQueries queries, Func<Stream> input)
        : this(queries: queries, input: input, environment: Environment.GetEnvironmentVariable) { }

    // environment reads the variables the tool takes from bash's environment, which are only TZ and TZDIR, for the
    // digest's days
    public StateCommandRunner(StateQueries queries, Func<Stream> input, Func<string, string?> environment)
    {
        this._queries = queries;
        this._input = input;
        this._environment = environment;
    }

    public static StateCommandRunner CreateDefault()
    {
        return new(queries: new StateQueries(TimeProvider.System), input: Console.OpenStandardInput);
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        Stream output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        StateCommand? command = StateCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            await error.WriteLineAsync($"{PROGRAM}: {problem}".AsMemory(), cancellationToken);
            await error.WriteLineAsync(USAGE.AsMemory(), cancellationToken);

            return Usage;
        }

        try
        {
            RefuseReplacedArguments(command);

            if (IsDirectories(command.Query))
            {
                return await DirectoriesAsync(command: command, output: output, cancellationToken: cancellationToken);
            }

            if (IsDigest(command.Query))
            {
                return await this.DigestAsync(command: command, output: output, cancellationToken: cancellationToken);
            }

            if (StateWrites.Handles(command.Query))
            {
                return await this.WriteAsync(command: command, output: output, cancellationToken: cancellationToken);
            }

            StateResult answer = await this.AnswerAsync(command: command, cancellationToken: cancellationToken);

            if (answer.Warning is not null)
            {
                await error.WriteLineAsync((WARNING_PREFIX + answer.Warning).AsMemory(), cancellationToken);
            }

            await output.WriteAsync(answer.Output, cancellationToken);
            await output.FlushAsync(cancellationToken);

            return answer.ExitCode;
        }
        catch (StateRefusedException exception)
        {
            return await FailAsync(error: error, message: exception.Message, status: Refused, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return Cancelled;
        }
        catch (IOException exception)
        {
            return await FailAsync(error: error, message: exception.Message, status: Failed, cancellationToken);
        }
    }

    private async ValueTask<int> WriteAsync(StateCommand command, Stream output, CancellationToken cancellationToken)
    {
        await using Stream input = this._input();
        ReadOnlyMemory<byte> printed = await StateWrites.WriteAsync(
            command: command,
            input: input,
            cancellationToken: cancellationToken
        );
        await output.WriteAsync(printed, cancellationToken);
        await output.FlushAsync(cancellationToken);

        return StateQueries.Answered;
    }

    // The daily digest's state (StateDigest)
    private static bool IsDigest(StateQuery query)
    {
        return query is StateQuery.DIGEST_DUE or StateQuery.SAVE_DIGEST_MARKER or StateQuery.PRUNE_SESSION_DENIALS;
    }

    private async ValueTask<int> DigestAsync(StateCommand command, Stream output, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the digest state is only kept on Linux");
        }

        StateResult answer = await StateDigest.RunAsync(
            command: command,
            timeZone: this._environment(TIME_ZONE),
            directory: this._environment(TIME_ZONE_DIRECTORY),
            cancellationToken: cancellationToken
        );
        await output.WriteAsync(answer.Output, cancellationToken);
        await output.FlushAsync(cancellationToken);

        return answer.ExitCode;
    }

    // The per-item state directories (StateDirectories)
    private static bool IsDirectories(StateQuery query)
    {
        return query is StateQuery.ENSURE_ITEM_DIR or StateQuery.LINK_PIVOT_DIR;
    }

    private static async ValueTask<int> DirectoriesAsync(
        StateCommand command,
        Stream output,
        CancellationToken cancellationToken
    )
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the state directories are only kept on Linux");
        }

        await output.WriteAsync(StateDirectories.Run(command), cancellationToken);
        await output.FlushAsync(cancellationToken);

        return StateQueries.Answered;
    }

    // An argument that was not UTF-8 reaches .NET with U+FFFD in place of the bad bytes, so it no longer names the
    // file bash would read
    private static void RefuseReplacedArguments(StateCommand command)
    {
        if (command.Options.Values.Any(value => value.Contains('\uFFFD', StringComparison.Ordinal)))
        {
            throw new StateRefusedException("an argument is not UTF-8");
        }
    }

    private ValueTask<StateResult> AnswerAsync(StateCommand command, CancellationToken cancellationToken)
    {
        return command.Query switch
        {
            StateQuery.INFRA_FAILURES or StateQuery.INVOCATIONS or StateQuery.LAST_DIAGNOSTIC => ValueTask.FromResult(
                AnswerItem(command)
            ),
            StateQuery.ENV_UNBLOCK_ATTEMPTS => ValueTask.FromResult(
                StateQueries.EnvUnblockAttempts(
                    sessionDirectory: command.Option(StateCommandParser.SessionDirectory),
                    itemId: command.Option(StateCommandParser.ItemId),
                    locale: TextLocale(command)
                )
            ),
            StateQuery.MARKER => ValueTask.FromResult(
                StateQueries.Marker(
                    sessionDirectory: command.Option(StateCommandParser.SessionDirectory),
                    itemType: command.Option(StateCommandParser.ItemType),
                    itemId: command.Option(StateCommandParser.ItemId),
                    kind: command.Option(StateCommandParser.Kind)
                )
            ),
            StateQuery.PRECHECK_RESULT => ValueTask.FromResult(
                StateQueries.PrecheckResult(
                    sessionDirectory: command.Option(StateCommandParser.SessionDirectory),
                    key: command.Option(StateCommandParser.Key),
                    sha: command.Option(StateCommandParser.Sha),
                    utf8: StateTextLocales.IsUtf8(command.OptionalOption(StateCommandParser.Ctype))
                )
            ),
            StateQuery.PULL_DURATION_BASELINE => ValueTask.FromResult(
                StateQueries.PullDurationBaseline(
                    stateDirectory: command.Option(StateCommandParser.StateDirectory),
                    owner: command.Option(StateCommandParser.Owner),
                    minSamples: command.Option(StateCommandParser.MinSamples)
                )
            ),
            StateQuery.PROJECT_CACHE => ProjectCache.LoadAsync(
                sessionDirectory: command.Option(StateCommandParser.SessionDirectory),
                repository: command.Option(StateCommandParser.Repository),
                cacheVersion: command.Option(StateCommandParser.CacheVersion),
                ttl: StateCommandParser.BashInteger(command.Option(StateCommandParser.Ttl)),
                now: StateCommandParser.BashInteger(command.Option(StateCommandParser.Now)),
                cancellationToken: cancellationToken
            ),
            StateQuery.RATE_LIMIT => ValueTask.FromResult(
                this._queries.RateLimit(
                    stateDirectory: command.Option(StateCommandParser.StateDirectory),
                    owner: command.Option(StateCommandParser.Owner),
                    locale: TextLocale(command)
                )
            ),
            _ => StateQueries.SessionDenialsSummaryAsync(
                file: command.Option(StateCommandParser.File),
                cancellationToken: cancellationToken
            ),
        };
    }

    // The queries over one item's file: <SESSION_BASE_DIR>/<type>_<id>.<suffix>
    private static StateResult AnswerItem(StateCommand command)
    {
        string session = command.Option(StateCommandParser.SessionDirectory);
        string type = command.Option(StateCommandParser.ItemType);
        string id = command.Option(StateCommandParser.ItemId);

        return command.Query switch
        {
            StateQuery.INFRA_FAILURES => StateQueries.InfraFailures(
                sessionDirectory: session,
                itemType: type,
                itemId: id,
                locale: TextLocale(command)
            ),
            StateQuery.INVOCATIONS => StateQueries.Invocations(
                sessionDirectory: session,
                itemType: type,
                itemId: id,
                locale: TextLocale(command)
            ),
            _ => StateQueries.LastDiagnostic(sessionDirectory: session, itemType: type, itemId: id),
        };
    }

    // The caller's locale for [[ =~ ^[0-9]+$ ]] (--ctype and --collate), null when not given or not one the tool knows
    private static GitTextLocale? TextLocale(StateCommand command)
    {
        return StateTextLocales.From(
            ctype: command.OptionalOption(StateCommandParser.Ctype),
            collate: command.OptionalOption(StateCommandParser.Collate)
        );
    }

    private static async ValueTask<int> FailAsync(
        TextWriter error,
        string message,
        int status,
        CancellationToken cancellationToken
    )
    {
        await error.WriteLineAsync($"{PROGRAM}: state: {message}".AsMemory(), cancellationToken);

        return status;
    }
}
