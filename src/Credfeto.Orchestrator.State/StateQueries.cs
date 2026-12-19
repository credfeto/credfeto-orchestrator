using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// The read-only lib/state queries: each reads the file its shell function reads and gives back what that function
// prints (or leaves in its global) and returns. Anything the tool cannot be sure to answer as bash would is refused.
public sealed class StateQueries
{
    public const int Answered = 0;

    public const int NotFound = 1;

    // session-denials-summary: jq failed (it exits 2; lib's caller only asks whether the status is 0)
    public const int JqFailed = 1;

    // rate-limit: not rate-limited, and the file is stale (expired or not a number), so bash removes it
    public const int Stale = 4;

    // runaway-backstop's answers
    public const string RUNAWAY = "runaway";
    public const string FIRST_TOUCH = "first-touch";
    public const string WORKED = "worked";

    // session-outcome's answers
    public const string STALLED = "stalled";
    public const string OUTCOME_OK = "ok";

    private static readonly byte[] Zero = "0"u8.ToArray();
    private static readonly byte[] ZeroCounts = "0 0"u8.ToArray();
    private static readonly byte[] SpaceZero = " 0"u8.ToArray();
    private static readonly byte[] Null = "null"u8.ToArray();

    private static readonly string[] PrecheckStatuses = ["pass", "fail", "timeout"];

    private readonly TimeProvider _timeProvider;

    public StateQueries(TimeProvider timeProvider)
    {
        this._timeProvider = timeProvider;
    }

    // load_infra_failure_count: INFRA_FAILURE_COUNT. locale is the caller's (StateTextLocales), null when unknown.
    public static StateResult InfraFailures(
        string sessionDirectory,
        string itemType,
        string itemId,
        GitTextLocale? locale
    )
    {
        return Counter(
            path: StatePaths.ItemFile(
                sessionDirectory: sessionDirectory,
                itemType: itemType,
                itemId: itemId,
                suffix: "infra-failures"
            ),
            locale: locale
        );
    }

    // load_env_unblock_attempts: ENV_UNBLOCK_ATTEMPTS
    public static StateResult EnvUnblockAttempts(string sessionDirectory, string itemId, GitTextLocale? locale)
    {
        return Counter(
            path: StatePaths.EnvUnblockAttempts(sessionDirectory: sessionDirectory, itemId: itemId),
            locale: locale
        );
    }

    // load_pr_invocation_counts / load_issue_invocation_counts: "<total> <idle>" when the line is two numbers
    // ([[ $line =~ ^([0-9]+)\ ([0-9]+)$ ]]: a 0x20 byte is never part of a character, so the two are the text either
    // side of the first space). An Issue's file also recovers the total from ${line%% *} alone (a pre-#1264
    // single-token file), idle then 0: everything before the first 0x20 byte, which bash cuts there even in a text
    // that is not UTF-8.
    public static StateResult Invocations(
        string sessionDirectory,
        string itemType,
        string itemId,
        GitTextLocale? locale
    )
    {
        string path = StatePaths.ItemFile(
            sessionDirectory: sessionDirectory,
            itemType: itemType,
            itemId: itemId,
            suffix: "invocations"
        );

        if (!StateFile.IsRegularFile(path))
        {
            return new(Output: ZeroCounts, ExitCode: Answered);
        }

        byte[] line = StateText.CommandSubstitutionDroppingNul(
            content: StateFile.ReadAsCat(path),
            droppedNul: out bool droppedNul
        );
        string? warning = droppedNul ? IgnoredNul(path) : null;
        int space = line.AsSpan().IndexOf((byte)' ');
        ReadOnlySpan<byte> total = space < 0 ? line : line.AsSpan(start: 0, length: space);

        if (
            space >= 0
            && StateText.IsDigits(text: total, locale: locale, path: path)
            && StateText.IsDigits(text: line.AsSpan(space + 1), locale: locale, path: path)
        )
        {
            return new(Output: line, ExitCode: Answered, Warning: warning);
        }

        if (
            StringComparer.Ordinal.Equals(x: itemType, y: StateCommandParser.Issue)
            && StateText.IsDigits(text: total, locale: locale, path: path)
        )
        {
            return new(Output: (byte[])[.. total, .. SpaceZero], ExitCode: Answered, Warning: warning);
        }

        return new(Output: ZeroCounts, ExitCode: Answered, Warning: warning);
    }

    // The runaway backstop oneshot's main ran before a session (slice 106 of ~110, #252), one word and a newline:
    //   runaway      [ "$total" -ge "$max" ] is true (BashTest: a side that is not a number makes it false, as bash's
    //                failed test did): main marks the item Blocked
    //   first-touch  a pull request with neither its invocation guard file nor its infra-failure file, as
    //                [ ! -f ] tested them: main initialises its board card
    //   worked       otherwise
    // <total> is the item's invocation total as the invocations read gave it, <max> MAX_PR_TOTAL_INVOCATIONS or
    // MAX_ISSUE_TOTAL_INVOCATIONS. An Issue is never first-touch here: main tests that later, on its own fingerprint
    public static StateResult RunawayBackstop(
        string sessionDirectory,
        string itemType,
        string itemId,
        string total,
        string max
    )
    {
        bool firstTouch =
            StringComparer.Ordinal.Equals(x: itemType, y: StateCommandParser.PullRequest)
            && !StateFile.IsRegularFile(
                StatePaths.ItemFile(
                    sessionDirectory: sessionDirectory,
                    itemType: itemType,
                    itemId: itemId,
                    suffix: "invocations"
                )
            )
            && !StateFile.IsRegularFile(
                StatePaths.ItemFile(
                    sessionDirectory: sessionDirectory,
                    itemType: itemType,
                    itemId: itemId,
                    suffix: "infra-failures"
                )
            );

        string answer = firstTouch ? FIRST_TOUCH : WORKED;

        if (BashTest.IsGreaterOrEqual(left: total, right: max))
        {
            answer = RUNAWAY;
        }

        return new(Output: Encoding.ASCII.GetBytes(answer + "\n"), ExitCode: Answered);
    }

    // The stalled-session policy record_session_outcome applied after each session (session_outcome_is_stalled in
    // bash until slice 108 of ~110, #252), one word and a newline: stalled when <quit> is exactly 1 (the session quit
    // believing a tool was denied), or when <noProgress> is exactly 1 (oneshot's PR no-progress branch ran) and
    // <denials> passes [[ =~ ^[0-9]+$ ]] and [ -gt 0 ]; else ok. Only ASCII digits can pass both: a non-ASCII digit the
    // regex takes in some locales is an "integer expected" error for the test, as is a count past 2^63-1, and either
    // makes it false. record_session_outcome writes the per-day line with the answer and alerts Discord when stalled
    public static StateResult SessionOutcome(string quit, string denials, string noProgress)
    {
        bool stalled =
            IsOne(quit)
            || IsOne(noProgress)
                && denials.Length > 0
                && !denials.AsSpan().ContainsAnyExceptInRange(lowInclusive: '0', highInclusive: '9')
                && BashTest.IsGreaterThanZero(denials);

        return new(Output: Encoding.ASCII.GetBytes((stalled ? STALLED : OUTCOME_OK) + "\n"), ExitCode: Answered);
    }

    private static bool IsOne(string flag)
    {
        return StringComparer.Ordinal.Equals(x: flag, y: "1");
    }

    // issue_plan_block_marked, issue_blocked_replan_marked and background_stall_marked: [ -f <marker> ]
    public static StateResult Marker(string sessionDirectory, string itemType, string itemId, string kind)
    {
        string path = StatePaths.ItemFile(
            sessionDirectory: sessionDirectory,
            itemType: itemType,
            itemId: itemId,
            suffix: kind
        );

        return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: StateFile.IsRegularFile(path) ? Answered : NotFound);
    }

    // load_last_diagnostic: cat <file> 2>/dev/null || true, whose output the caller takes through $(...): the file's
    // bytes with every NUL byte dropped (with a warning, as bash's command substitution warns), and nothing when it
    // cannot be read, or is not a regular file (a FIFO is never opened: cat would wait for a writer there)
    public static StateResult LastDiagnostic(string sessionDirectory, string itemType, string itemId)
    {
        string path = StatePaths.ItemFile(
            sessionDirectory: sessionDirectory,
            itemType: itemType,
            itemId: itemId,
            suffix: "last-diagnostic"
        );

        if (!StateFile.IsRegularFile(path))
        {
            return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: Answered);
        }

        byte[] content = StateText.DroppingNul(content: StateFile.ReadAsCat(path), droppedNul: out bool droppedNul);

        return new(Output: content, ExitCode: Answered, Warning: droppedNul ? IgnoredNul(path) : null);
    }

    // load_precheck_result: the status (pass, fail or timeout) when the record's first line is exactly sha, read as
    // { IFS= read -r sha && IFS= read -r status; } < file reads two lines, each ended by a newline (StateRead), which
    // with a UTF-8 LC_CTYPE (utf8 true) differs only where a NUL or 0x01 byte follows a character's lead byte. With an
    // unknown LC_CTYPE (null) a file both ways read alike is answered, any other is refused. A file that cannot be
    // read, or ends before the second newline, is no answer.
    public static StateResult PrecheckResult(string sessionDirectory, string key, string sha, bool? utf8)
    {
        string path = StatePaths.Precheck(sessionDirectory: sessionDirectory, key: key);

        if (sha.Length == 0 || !StateFile.IsRegularFile(path))
        {
            return NoAnswer();
        }

        byte[] content = StateFile.ReadAsCat(path);

        if (utf8 is bool known)
        {
            return PrecheckStatus(content: content, sha: sha, utf8: known);
        }

        StateResult bytes = PrecheckStatus(content: content, sha: sha, utf8: false);
        StateResult characters = PrecheckStatus(content: content, sha: sha, utf8: true);

        return bytes.ExitCode == characters.ExitCode && bytes.Output.Span.SequenceEqual(characters.Output.Span)
            ? bytes
            : throw new StateRefusedException(
                "the read of " + path + " depends on the locale, and the tool was not told the caller's LC_CTYPE"
            );
    }

    private static StateResult PrecheckStatus(byte[] content, string sha, bool utf8)
    {
        int position = 0;

        if (
            !StateRead.TryReadLine(content: content, position: ref position, utf8: utf8, value: out byte[] cached)
            || !StateRead.TryReadLine(content: content, position: ref position, utf8: utf8, value: out byte[] status)
            || !cached.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(sha))
            || !PrecheckStatuses.Any(known => status.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(known)))
        )
        {
            return NoAnswer();
        }

        return new(Output: status, ExitCode: Answered);
    }

    // pull_duration_baseline: the median of the lines grep -E '^[0-9]+$' prints from the owner's pull durations
    // (StateGrep), or nothing and status 1 with none, or when [ "${count}" -ge "${minSamples}" ] does not hold: fewer
    // than minSamples of them, or a minSamples [ cannot read as a number (StateText.TryLegalNumber), which it fails
    public static StateResult PullDurationBaseline(string stateDirectory, string owner, string minSamples)
    {
        string path = StatePaths.PullDurations(stateDirectory: stateDirectory, owner: owner);
        List<byte[]> samples = StateFile.IsRegularFile(path) ? StateFile.GrepDigitLines(path) : [];

        if (
            samples.Count == 0
            || !StateText.TryLegalNumber(text: minSamples, value: out long minimum)
            || samples.Count < minimum
        )
        {
            return NoAnswer();
        }

        // sort -n (by value, however long; equal values in byte order, which every locale's collation gives digit
        // strings), then awk's a[int((NR+1)/2)], printed as written
        samples.Sort(NumericOrder);
        byte[] median = samples[(samples.Count + 1) / 2 - 1];

        return new(Output: (byte[])[.. median, (byte)'\n'], ExitCode: Answered);
    }

    // is_owner_rate_limited: 1 with no rate-limit file or one cat cannot read, else reset=$(cat file) (NUL bytes
    // dropped with a warning) and Stale (bash removes the file and returns 1) when [[ $reset =~ ^[0-9]+$ ]] fails in
    // the caller's locale (StateTextLocales; null when unknown, where only ASCII text is answered) or the reset second
    // has come ([ now -ge reset ]); 0 (rate-limited) while it is ahead, and also when [ cannot read reset as a number
    // (an English-collation digit that is not ASCII, or past 2^63-1), as its failure takes the "not yet" branch
    public StateResult RateLimit(string stateDirectory, string owner, GitTextLocale? locale)
    {
        string path = StatePaths.RateLimit(stateDirectory: stateDirectory, owner: owner);

        if (!StateFile.IsRegularFile(path))
        {
            return NoAnswer();
        }

        byte[] value = StateText.CommandSubstitutionDroppingNul(
            content: StateFile.ReadAsCat(path: path, failed: out bool failed),
            droppedNul: out bool droppedNul
        );
        string? warning = droppedNul ? IgnoredNul(path) : null;

        if (failed)
        {
            return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: NotFound, Warning: warning);
        }

        if (!StateText.IsDigits(text: value, locale: locale, path: path))
        {
            return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: Stale, Warning: warning);
        }

        int status =
            StateText.TryLegalNumber(text: value, value: out long reset)
            && this._timeProvider.GetUtcNow().ToUnixTimeSeconds() >= reset
                ? Stale
                : Answered;

        return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: status, Warning: warning);
    }

    // summarise_session_denials_day: [ ! -f file ] prints null (a FIFO is never opened); else jq -R -s -c's output
    // for what it read, and jq's failure as status 1 with a jq-style message: a file that cannot be opened (or has gone
    // since [ -f ]) is summarised as no text, as jq runs its program over the empty input it slurped, and a read that
    // fails keeps what was read before it. A FIFO put in the file's place after [ -f ] is read without waiting for a
    // writer (jq would wait).
    public static ValueTask<StateResult> SessionDenialsSummaryAsync(string file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!StateFile.IsRegularFile(file))
        {
            return ValueTask.FromResult(new StateResult(Output: Null, ExitCode: Answered));
        }

        byte[] content = StateFile.ReadAsJq(path: file, error: out string? error, opened: out bool opened);
        byte[] summary = SessionDenialsSummary.SummariseRawInput(content);

        if (error is null)
        {
            return ValueTask.FromResult(new StateResult(Output: summary, ExitCode: Answered));
        }

        string message = opened ? "jq: error: " + error : "jq: error: Could not open file " + file + ": " + error;

        return ValueTask.FromResult(new StateResult(Output: summary, ExitCode: JqFailed, Warning: message));
    }

    // load_infra_failure_count / load_env_unblock_attempts: [ -f ] || 0, then value=$(cat file 2>/dev/null) and the
    // value when [[ $value =~ ^[0-9]+$ ]] in the caller's locale, as it was written (leading zeros and all), else 0
    private static StateResult Counter(string path, GitTextLocale? locale)
    {
        if (!StateFile.IsRegularFile(path))
        {
            return new(Output: Zero, ExitCode: Answered);
        }

        byte[] value = StateText.CommandSubstitutionDroppingNul(
            content: StateFile.ReadAsCat(path),
            droppedNul: out bool droppedNul
        );
        string? warning = droppedNul ? IgnoredNul(path) : null;

        return StateText.IsDigits(text: value, locale: locale, path: path)
            ? new(Output: value, ExitCode: Answered, Warning: warning)
            : new(Output: Zero, ExitCode: Answered, Warning: warning);
    }

    private static string IgnoredNul(string path)
    {
        return "warning: ignored a NUL byte in " + path + ", as bash's command substitution does";
    }

    private static StateResult NoAnswer()
    {
        return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: NotFound);
    }

    private static int NumericOrder(byte[] left, byte[] right)
    {
        ReadOnlySpan<byte> leftValue = left.AsSpan().TrimStart((byte)'0');
        ReadOnlySpan<byte> rightValue = right.AsSpan().TrimStart((byte)'0');
        int compared = leftValue.Length.CompareTo(rightValue.Length);

        if (compared == 0)
        {
            compared = leftValue.SequenceCompareTo(rightValue);
        }

        return compared != 0 ? compared : left.AsSpan().SequenceCompareTo(right);
    }
}
