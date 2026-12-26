using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// main's CI gate for PullRequestRest (slice 124 of ~128 of #252), as lib/github-status and lib/fingerprints run it:
// annotate_pr_json_head_check_runs inside main's $(...) (pr_json_has_pending_ci_checks,
// head_commit_has_running_check_runs and jq -c), pr_ci_gate (date +%s, the tool's discovery pr-ci-gate and, for
// pending-restart, save_pr_head_oid) and clear_pr_ci_pending_state
internal static class RestCiGate
{
    public const string Clear = "clear";

    public const string Pending = "pending";

    public const string TimedOut = "timed-out";

    public const string Unknown = "unknown";

    private const string PENDING_RESTART = "pending-restart";

    private const string CANNOT_TELL = " - cannot tell whether the pull request's CI checks are pending";

    // The answers pr_ci_gate takes as they are
    private static readonly IReadOnlyList<string> Gates = [Clear, Pending, TimedOut];

    // pr_json=$(annotate_pr_json_head_check_runs "${pr_json}" "${item_id}" "${item_repo}")
    public static void Annotate(RestRun run)
    {
        byte[] json = run.State.Json;
        byte[] printed = Annotated(run: run, json: json);
        run.State.Json = CommandSubstitution.Text(printed);
    }

    // pr_ci_gate "${item_id}" "${pr_json}": _PR_CI_GATE
    public static string Gate(RestRun run)
    {
        byte[] head = run.Field(RestFields.HEAD_SHA);
        byte[] now = run.Now();
        List<ReadOnlyMemory<byte>> arguments =
        [
            RestRun.Ascii("discovery"),
            RestRun.Ascii("pr-ci-gate"),
            RestRun.Ascii("--state-file"),
            StateFile(run),
        ];

        if (head.Length > 0)
        {
            arguments.AddRange([RestRun.Ascii("--head-sha"), head]);
        }

        arguments.AddRange([
            RestRun.Ascii("--now"),
            now,
            RestRun.Ascii("--timeout-minutes"),
            run.Request.CiTimeoutMinutes,
        ]);

        ShellIo piped = ShellIo.Piped(bytes: run.State.Json, output: ShellOutput.Capture, errors: ShellErrors.Inherit);
        ChildOutput output = run.Tool(arguments: arguments, io: piped);

        if (output.Status != 0)
        {
            run.Warn(
                run.ToolText(" discovery pr-ci-gate failed (exit " + RestRun.Number(output.Status) + ")" + CANNOT_TELL)
            );

            return Unknown;
        }

        return Answered(run: run, answer: RestRun.DropNul(output.Output.Span), head: head, now: now);
    }

    // clear_pr_ci_pending_state "${item_id}": rm -f "${state_file}" 2>/dev/null || true
    public static void ClearPending(RestRun run)
    {
        run.RemoveQuietly(StateFile(run));
    }

    // pr_head_oid_file_path: "${SESSION_BASE_DIR}/PullRequest_<id>.pending_ci", as its $(...) keeps it
    public static byte[] StateFile(RestRun run)
    {
        byte[] path =
        [
            .. run.Request.SessionDirectory.Span,
            .. "/PullRequest_"u8,
            .. run.Request.Number.Span,
            .. ".pending_ci"u8,
        ];

        return CommandSubstitution.Text(path);
    }

    // pr_ci_gate's case on "${answer}" (what the tool printed and the x): the gate
    private static string Answered(RestRun run, byte[] answer, byte[] head, byte[] now)
    {
        string? known = Gates.FirstOrDefault(gate => IsLine(answer: answer, word: gate));

        if (known is not null)
        {
            return known;
        }

        if (IsLine(answer: answer, word: PENDING_RESTART))
        {
            SaveHead(run: run, head: head, now: now);

            return Pending;
        }

        run.Warn(run.ToolText(" discovery pr-ci-gate printed an answer the shell cannot read" + CANNOT_TELL));

        return Unknown;
    }

    // "<word>\nx": the answer is the word and one newline
    private static bool IsLine(byte[] answer, string word)
    {
        byte[] expected = [.. RestRun.Ascii(word), (byte)'\n'];

        return answer.AsSpan().SequenceEqual(expected);
    }

    // save_pr_head_oid "${item_id}" "${head}" "${now}": mkdir -p || die, printf '%s %s\n' > file || die
    private static void SaveHead(RestRun run, byte[] head, byte[] now)
    {
        byte[] stateFile = StateFile(run);
        run.MakeSessionDirectory();
        byte[] content = [.. head, (byte)' ', .. now, (byte)'\n'];
        run.WriteOrDie(path: stateFile, content: content, reason: RestDeaths.CI_STATE_FILE);
    }

    // annotate_pr_json_head_check_runs' output, before main's $(...) keeps it
    private static byte[] Annotated(RestRun run, byte[] json)
    {
        (int pendingStatus, _) = run.Predicate(
            name: "pr-has-pending-ci-checks",
            json: json,
            options: [],
            output: ShellOutput.Null,
            errors: ShellErrors.Null
        );

        if (pendingStatus == 0)
        {
            return json;
        }

        byte[] head = run.Field(RestFields.HEAD_SHA);

        if (head.Length == 0)
        {
            return json;
        }

        int running = RunningCheckRuns(run: run, head: head);

        return running switch
        {
            0 => MarkRunning(run: run, json: json),
            1 => json,
            _ => WarnedLookup(run: run, json: json),
        };
    }

    // head_commit_has_running_check_runs "${repo_full}" "${head}": 0, 1 or 2
    private static int RunningCheckRuns(RestRun run, byte[] head)
    {
        if (run.Request.Repository.IsEmpty)
        {
            return 2;
        }

        byte[] read = RestRun.Ascii("has-running-check-runs");
        byte[] repo = RestRun.Ascii("--repo");
        byte[] sha = RestRun.Ascii("--sha");
        ShellIo io = ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Null, errors: ShellErrors.Inherit);
        (int status, _) = run.ChecksRead(words: [read, repo, run.Request.Repository, sha, head], io: io);

        return status is 0 or 1 ? status : 2;
    }

    // printf '%s' "${pr_json}" | jq -c '.headCheckRunsRunning = true' 2> /dev/null || printf '%s' "${pr_json}"
    private static byte[] MarkRunning(RestRun run, byte[] json)
    {
        byte[] jq = RestRun.Ascii("jq");
        byte[] compact = RestRun.Ascii("-c");
        byte[] filter = RestRun.Ascii(".headCheckRunsRunning = true");
        ShellIo piped = ShellIo.Piped(bytes: json, output: ShellOutput.Capture, errors: ShellErrors.Null);
        ChildOutput output = run.Run(path: run.Plan.Jq, arguments: [jq, compact, filter], io: piped);
        byte[] printed = output.Output.ToArray();

        return output.Status == 0 ? printed : [.. printed, .. json];
    }

    // The lookup's warning, then the JSON as it was
    private static byte[] WarnedLookup(RestRun run, byte[] json)
    {
        byte[] line = run.PullRequestLine(": judging CI from the PR's check rollup alone this time"u8.ToArray());
        byte[] warning = [.. "Failed to look up the check runs on the head commit of "u8, .. line];
        run.Warn(warning);

        return json;
    }
}
