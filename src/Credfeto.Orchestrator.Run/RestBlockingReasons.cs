using System;

namespace Credfeto.Orchestrator.Run;

// The reasons RestBlocking builds beyond a fixed text (slice 124 of ~128 of #252):
// block_pr_for_idle_exhausted_no_progress' four, its next phase (pr_next_phase_for_board_status) and
// append_last_diagnostic_to_reason
internal static class RestBlockingReasons
{
    private const string START = "This PR's automation idle-invocation budget (";

    private const string UNTIL = " Blocking this PR until a human investigates.";

    private const string COMMENT =
        ") is exhausted while a trusted comment newer than the automation's last session is still unaddressed: the sessions"
        + " made no progress on it.";

    private const string LOOKUP =
        "lookup of which checks are required failed, so a failed required check could not be ruled out.";

    // The reason for has_unaddressed_comment ("true" when unaddressed) and required_checks_unknown (main's
    // pr_required_checks_lookup_failed)
    public static byte[] NoProgress(RestRun run, bool unaddressed)
    {
        bool unknown = run.State.LookupFailed.AsSpan().SequenceEqual("true"u8);

        string end = (unaddressed, unknown) switch
        {
            (true, true) => COMMENT + " The " + LOOKUP + UNTIL,
            (true, false) => COMMENT + " No required check has failed." + UNTIL,
            (false, true) => ") is exhausted with no known blocking reason, but the "
                + LOOKUP
                + " There is no unaddressed review request."
                + UNTIL,
            _ =>
                ") is exhausted with no known blocking reason - no required check has failed and there is no unaddressed review"
                    + " request."
                    + UNTIL,
        };

        return RestBlocking.Text(start: START, run: run, end: end);
    }

    // next_phase=$(pr_next_phase_for_board_status <status> "${pr_json}" <required_checks_unknown>), or "none (the board
    // status names no phase)" when it returned non-zero
    public static byte[] NextPhase(RestRun run, byte[] boardStatus)
    {
        byte[] unknown = run.State.LookupFailed.Length > 0 ? run.State.LookupFailed : "false"u8.ToArray();
        (byte[] Output, int Status)? answer = run.ChecksText(
            query: "next-phase",
            input: run.State.Json,
            options: [RestRun.Ascii("--board-status"), boardStatus, RestRun.Ascii("--required-checks-unknown"), unknown]
        );

        return answer is { Status: 0 } read
            ? CommandSubstitution.Text(read.Output)
            : "none (the board status names no phase)"u8.ToArray();
    }

    // $(append_last_diagnostic_to_reason PullRequest <number> <reason>): the last session's diagnostic
    // (load_last_diagnostic), cut by truncate_for_display (2>/dev/null; the diagnostic itself when that failed), each
    // backtick a quote, in a code fence after the reason
    public static byte[] WithLastDiagnostic(RestRun run, byte[] reason)
    {
        (byte[] Output, int Status)? answer = run.StateRead(
            query: "last-diagnostic",
            options:
            [
                RestRun.Ascii("--session-dir"),
                run.Request.SessionDirectory,
                RestRun.Ascii("--type"),
                RestRun.Ascii("PullRequest"),
                RestRun.Ascii("--id"),
                run.Request.Number,
            ]
        );
        byte[] diagnostic = answer is { } read ? CommandSubstitution.Text(read.Output) : [];

        if (diagnostic.Length == 0)
        {
            return CommandSubstitution.Text(reason);
        }

        byte[] truncated = run.DiscordText(
            command: "truncate",
            options: [RestRun.Ascii("--max-length"), RestRun.Ascii("900")],
            text: diagnostic,
            quiet: true
        ) ?? diagnostic;

        for (int i = 0; i < truncated.Length; ++i)
        {
            if (truncated[i] == (byte)'`')
            {
                truncated[i] = (byte)'\'';
            }
        }

        return CommandSubstitution.Text([
            .. reason,
            .. "\n\nLast session's diagnostic:\n```\n"u8,
            .. truncated,
            .. "\n```"u8,
        ]);
    }
}
