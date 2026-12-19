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
    // A step of a write failed as the shell command it replaces would have, and the files are as it left them
    public const int StepFailed = 1;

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
               credfeto-orchestrator state runaway-backstop --session-dir <dir> --type <type> --id <id> --total <n>
                   --max <n>
               credfeto-orchestrator state session-outcome --quit <flag> --denials <n> --no-progress <flag>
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
        it: one it cannot read as a number gives no baseline. runaway-backstop (--type PullRequest or Issue) answers
        oneshot main's runaway backstop with one word a line: runaway when [ --total -ge --max ] is true as bash's test
        reads the two (a side it cannot read as a number makes it false), else, for a pull request whose invocation and
        infra-failure files [ -f ] both finds absent, first-touch, else worked. session-outcome reads no file: it
        answers record_session_outcome's policy for the session that just ran with one word a line, stalled when
        --quit is 1, or when --no-progress is 1 and --denials is ASCII digits [ -gt 0 ] reads as above zero (past
        2^63-1 is not a number), else ok.

        save-infra-failures, save-invocations, save-env-unblock-attempts, save-rate-limit, clear-rate-limit, mark,
        clear, save-digest-marker, prune-session-denials and save-project-cache take the steps the bash they replaced
        took, with the system calls GNU coreutils 9.12 and bash 5.3 make, on the paths that bash built by joining the
        arguments as they are (any text: an empty value, a slash, .. or a leading dash included):
        save-infra-failures (save_infra_failure_count), save-invocations (save_pr_invocation_counts and
        save_issue_invocation_counts, "<total> <idle>") and save-env-unblock-attempts (save_env_unblock_attempts) run
        mkdir -p of --session-dir, then > of the value and a newline to <type>_<id>.<file>; save-rate-limit
        (save_rate_limit) mkdir -p of the dirname of <state-dir>/<owner>/rate-limit, then > of --reset;
        clear-rate-limit (clear_owner_rate_limit) rm -f of that file; mark (mark_capped_block_for_forgiveness,
        mark_env_unblock_cap_notified, mark_issue_plan_block, mark_issue_blocked_replan, mark_background_stall) mkdir -p
        of --session-dir, whose failure is ignored, then touch of <type>_<id>.<kind>; clear (the clear_ functions,
        reset_env_unblock_attempts and rearm_closed_issue_markers, one call for each file) rm -f of that file;
        save-digest-marker (save_daily_digest_marker) mkdir -p of <state-dir>/<owner>, its failure ignored, > of --day
        to last-digest-sent.tmp, then mv of that over last-digest-sent; prune-session-denials
        (prune_session_denials_files) works out the cutoff as date -d "<today> -<n> day" does in TZ and TZDIR, then
        for each <state-dir>/<owner>/session-denials.<day> in the glob's order (strcoll) whose name [ -f ] takes, whose
        day the date regex takes and which [[ < ]] puts before the cutoff, in the caller's locale (LC_ALL, else
        LC_CTYPE or LC_COLLATE, else LANG, from the environment), rm -f of the file; save-project-cache
        (save_project_cache) mkdir -p of --session-dir, then > of the bytes jq -n writes to project-cache.json. mkdir -p
        makes each missing directory under the umask (a parent given the owner's write and search when the umask takes
        them), > opens with O_CREAT and O_TRUNC (links followed, a file written in place), touch opens without
        blocking and sets the times by name when it cannot open, rm -f lstats and unlinks (nothing there is success, a
        directory a failure) and mv renames, moves into a directory, or copies across file systems, as each command
        does.

        save-precheck-result, save-last-diagnostic, record-pull-duration, record-preflight-failure and
        append-session-denials take their functions' steps the same way, on the paths the functions build (their $(...)
        dropping the trailing newlines): save-precheck-result (save_precheck_result) mkdir -p of --session-dir, its
        failure ignored, then > of the sha and the status, each with a newline, to <key>.precheck.tmp and mv -f of that
        over <key>.precheck, with rm -f of the .tmp when either failed; save-last-diagnostic (save_last_diagnostic)
        mkdir -p of --session-dir, its failure ignored, then > of the text (stdin up to the newline a here-string ends
        it with) to <type>_<id>.last-diagnostic; record-pull-duration (record_pull_duration) mkdir -p of the dirname of
        <state-dir>/<owner>/pull-durations, then, from the lines grep -E '^[0-9]+$' prints of that file when [ -f ]
        takes it (ASCII digits in every locale; none from the 96 KiB read that holds the first NUL byte on, or from a
        file with a hole; what grep says on stderr follows the prefix below) and of --duration, > of the last
        --history-size of them to pull-durations.tmp and mv of that over the file, the .tmp left when mv fails;
        record-preflight-failure (record_preflight_failure) reads the first line of <type>_<id>.preflight-failure, when
        [ -f ] takes it, as read -r image head failures does in the caller's locale, and when the image and the head
        are --image and --head and [[ =~ ^[0-9]+$ ]] takes the failures works out $((failures + 1)) as bash does (a
        leading 0 is octal, 64 bits wrapping; an error in it fails the write with bash's message and nothing done),
        else 1, then mkdir -p of --session-dir and > of "<image> <head> <failures>" to the record, and prints
        "<image> <failures>"; append-session-denials (append_session_denials_line) mkdir -p of the file's directory, its
        failure ignored, then >> of the tab-separated line to <state-dir>/<owner>/session-denials.<day> (opened with
        O_APPEND, links followed). The locale is the caller's, from the environment, as for the prune.

        digest-due prints daily_digest_first_due_day's answer from the digest marker (nothing, or the first day the
        daily digest is due for and, when the retention period moved it forward, "catch-up <marker date>"), or exits 1
        when date cannot work out the day before --today; it reads the marker's first line as read -r does (the blanks
        at either end dropped), tests its shape with [[ =~ ]] and compares it with [[ < ]] (strcoll) in the caller's
        locale (--ctype and --collate as for the counters; without them a marker read differently by locale is
        refused, and with a locale the tool does not know one with a non-ASCII first line), and works out the days as
        GNU date 9.12 and glibc 2.44 do in the time zone TZ and TZDIR give: a zone file, /etc/localtime when TZ is
        unset, UTC when it is empty or names nothing, or a POSIX TZ string, with a day whose midnight the zone skips
        failing as date fails on it and a result on one moved as mktime moves it.

        ensure-item-dir takes ensure_item_state_dir's steps: mkdir -p of the directory, then, when that worked,
        chmod 0700 of the part before its last slash and of the directory, both tried. link-pivot-dir takes
        link_pivot_pr_item_dir's: the Issue's directory made the same way (or stop), touch of --activity, then the PR's
        path left when [ -L ] finds a link there, kept when [ -d ] finds a directory that find -mindepth 1 -print -quit
        prints from or fails on, else removed with rmdir (or stop) when a directory, left when [ -e ] finds anything
        else, and then made a link with ln -s to the part of --issue-dir after its last slash. It always exits 0 once it
        has run, and prints a word on a line for each line link_pivot_pr_item_dir showed, in order: issue-dir-failed
        (the Issue's directory could not be made, nothing after), activity-failed (touch failed), kept (the PR's own
        directory kept), remove-failed (rmdir failed) and link-failed (ln -s failed); nothing when every step worked or
        stopped quietly at a link or something other than a directory.

        project-cache answers load_project_cache from lib/workflow-board's project-cache.json, whatever the file holds,
        as the function's jq and bash would, with --ttl and --now the TTL and the clock as bash's arithmetic evaluated
        them (integers as bash prints them): on a hit (0) an empty line, the project id and the Status field id (each
        on a line, every backslash doubled and every newline written \n, as printf %b gives them back), then the name
        and the id of each option the function's read loop assigns, in its order and repeats included, each on a line
        of its own; a miss (1) prints nothing. save-project-cache's options come from stdin in the order given.

        Exit codes for the commands that take bash's steps: 0 every step bash would have taken worked; 1 a step failed
        as the shell command would have (the counters, the rate limit and the project cache: mkdir -p or the write;
        mark: touch; clear and clear-rate-limit: rm -f; save-digest-marker: the write or mv; prune-session-denials: the
        cutoff, so nothing is removed, or an rm -f, the rest still tried; save-precheck-result: the write or mv;
        save-last-diagnostic and append-session-denials: the write; record-pull-duration: mkdir -p, the write or mv;
        record-preflight-failure: the arithmetic, mkdir -p or the write; ensure-item-dir: mkdir -p, or either chmod,
        both tried), with the files left as bash leaves them and
        one line on stderr for each failed step; 2 a usage error; 3 refused with nothing changed: an argument that is
        not UTF-8, a > or >> into a FIFO with no reader, where bash would wait for ever, a save-last-diagnostic stdin
        that does not end with a newline, a record-pull-duration --history-size that is not a positive number (1 to 18
        digits, no leading zero), and for prune-session-denials a --today not shaped as date +%Y-%m-%d prints it, a day
        count that is not a plain number, a TZ rule whose month glibc reads out of bounds (M0, or M13 and above) or, in
        a locale the tool does not know, a day that is not ASCII or that the known locales read differently
        (record-preflight-failure: a record line or count read differently); for record-preflight-failure also a
        --session-dir mkdir -p takes as --help or --version, which the lib's SESSION_BASE_DIR never is; for
        ensure-item-dir and link-pivot-dir only paths the lib never builds, which the commands would read as options or
        expressions (a --dir or --issue-dir with no slash that starts with a dash, a --pr-dir or --activity that starts
        with a dash when --issue-dir does not, an --activity of -, a --pr-dir of ( or !, and an --issue-dir whose last
        part starts with a dash); 125 an unexpected failure part-way.

        Exit codes for the other commands: 0 or 1 the answer, 0 written; 4 (rate-limit) not rate-limited and the file is
        stale, so the caller removes it; 2 a usage error; 3 the query cannot be answered exactly as bash would (an
        argument that is not UTF-8, a file that cannot be read or holds a NUL byte, or text bash reads by the locale's
        rules, which for infra-failures, invocations, env-unblock-attempts and rate-limit is only non-ASCII text in a
        locale the tool does not know or with no --ctype and --collate, and for precheck-result only a record read
        differently in C and UTF-8 locales without a --ctype it knows; the marker, last-diagnostic,
        pull-duration-baseline and project-cache reads refuse only an argument that is not UTF-8), so lib/state answers
        it, or a digest-due --today that is not shaped as date +%Y-%m-%d prints it, a day count that is not a plain
        number or a TZ rule whose month glibc reads out of bounds (M0, or M13 and above); 125 the answer could not be
        written.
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
            return await this.DispatchAsync(
                command: command,
                output: output,
                error: error,
                cancellationToken: cancellationToken
            );
        }
        catch (StateStepFailedException exception)
        {
            return await StepsFailedAsync(error: error, failure: exception, cancellationToken: cancellationToken);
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

    private async ValueTask<int> DispatchAsync(
        StateCommand command,
        Stream output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        RefuseReplacedArguments(command);

        if (IsDirectories(command.Query))
        {
            return await DirectoriesAsync(command: command, output: output, cancellationToken: cancellationToken);
        }

        if (IsShellWrite(command.Query))
        {
            return await this.ShellWriteAsync(command: command, cancellationToken: cancellationToken);
        }

        if (IsDigest(command.Query))
        {
            return await this.DigestAsync(command: command, output: output, cancellationToken: cancellationToken);
        }

        if (IsShellRecord(command.Query))
        {
            return await this.RecordAsync(
                command: command,
                output: output,
                error: error,
                cancellationToken: cancellationToken
            );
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

    private static bool IsShellRecord(StateQuery query)
    {
        return query
            is StateQuery.SAVE_PRECHECK_RESULT
                or StateQuery.SAVE_LAST_DIAGNOSTIC
                or StateQuery.RECORD_PULL_DURATION
                or StateQuery.RECORD_PREFLIGHT_FAILURE
                or StateQuery.APPEND_SESSION_DENIALS;
    }

    // The record writes that take the shell commands' steps (StateShellRecords): what the function printed goes to
    // stdout, what its grep said to stderr
    private async ValueTask<int> RecordAsync(
        StateCommand command,
        Stream output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the state files are only written on Linux");
        }

        await using Stream input = this._input();
        StateResult result = await StateShellRecords.RunAsync(
            command: command,
            input: input,
            environment: this._environment,
            cancellationToken: cancellationToken
        );

        foreach (string line in result.Warning?.Split('\n') ?? [])
        {
            await error.WriteLineAsync((WARNING_PREFIX + line).AsMemory(), cancellationToken);
        }

        await output.WriteAsync(result.Output, cancellationToken);
        await output.FlushAsync(cancellationToken);

        return result.ExitCode;
    }

    // The writes that take the shell commands' steps (StateShellWrites), printing nothing
    private static bool IsShellWrite(StateQuery query)
    {
        return query
            is StateQuery.SAVE_INFRA_FAILURES
                or StateQuery.SAVE_INVOCATIONS
                or StateQuery.SAVE_ENV_UNBLOCK_ATTEMPTS
                or StateQuery.SAVE_RATE_LIMIT
                or StateQuery.CLEAR_RATE_LIMIT
                or StateQuery.MARK
                or StateQuery.CLEAR
                or StateQuery.SAVE_DIGEST_MARKER
                or StateQuery.PRUNE_SESSION_DENIALS
                or StateQuery.SAVE_PROJECT_CACHE;
    }

    private async ValueTask<int> ShellWriteAsync(StateCommand command, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the state files are only written on Linux");
        }

        await using Stream input = this._input();
        await StateShellWrites.RunAsync(
            command: command,
            input: input,
            environment: this._environment,
            cancellationToken: cancellationToken
        );

        return StateQueries.Answered;
    }

    // One line for each step that failed
    private static async ValueTask<int> StepsFailedAsync(
        TextWriter error,
        StateStepFailedException failure,
        CancellationToken cancellationToken
    )
    {
        foreach (string line in failure.Message.Split('\n'))
        {
            await error.WriteLineAsync((WARNING_PREFIX + line).AsMemory(), cancellationToken);
        }

        return StepFailed;
    }

    // The daily digest's first day due (StateDigest)
    private static bool IsDigest(StateQuery query)
    {
        return query == StateQuery.DIGEST_DUE;
    }

    private async ValueTask<int> DigestAsync(StateCommand command, Stream output, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the digest state is only kept on Linux");
        }

        StateResult answer = StateDigest.Run(
            command: command,
            timeZone: this._environment(TIME_ZONE),
            directory: this._environment(TIME_ZONE_DIRECTORY)
        );
        await output.WriteAsync(answer.Output, cancellationToken);
        await output.FlushAsync(cancellationToken);

        return answer.ExitCode;
    }

    // The per-item state directories (StateShellDirectories)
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

        StateResult result = StateShellDirectories.Run(command);
        await output.WriteAsync(result.Output, cancellationToken);
        await output.FlushAsync(cancellationToken);

        return result.ExitCode;
    }

    // An argument that was not UTF-8 reaches .NET with U+FFFD in place of the bad bytes, so it no longer names the
    // file bash would read. session-outcome reads no file, and only an exact 1 or ASCII digits count in its answer,
    // which a replaced byte never is, so it answers as bash did whatever the bytes were
    private static void RefuseReplacedArguments(StateCommand command)
    {
        if (
            command.Query != StateQuery.SESSION_OUTCOME
            && command.Options.Values.Any(value => value.Contains('\uFFFD', StringComparison.Ordinal))
        )
        {
            throw new StateRefusedException("an argument is not UTF-8");
        }
    }

    private ValueTask<StateResult> AnswerAsync(StateCommand command, CancellationToken cancellationToken)
    {
        return command.Query switch
        {
            StateQuery.INFRA_FAILURES
            or StateQuery.INVOCATIONS
            or StateQuery.LAST_DIAGNOSTIC
            or StateQuery.RUNAWAY_BACKSTOP => ValueTask.FromResult(AnswerItem(command)),
            StateQuery.SESSION_OUTCOME => ValueTask.FromResult(SessionOutcome(command)),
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

    // session-outcome: the stalled-session policy, which reads no file
    private static StateResult SessionOutcome(StateCommand command)
    {
        return StateQueries.SessionOutcome(
            quit: command.Option(StateCommandParser.Quit),
            denials: command.Option(StateCommandParser.Denials),
            noProgress: command.Option(StateCommandParser.NoProgress)
        );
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
            StateQuery.RUNAWAY_BACKSTOP => StateQueries.RunawayBackstop(
                sessionDirectory: session,
                itemType: type,
                itemId: id,
                total: command.Option(StateCommandParser.Total),
                max: command.Option(StateCommandParser.Max)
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
