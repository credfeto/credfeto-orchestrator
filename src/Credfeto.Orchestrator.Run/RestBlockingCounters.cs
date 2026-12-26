using System;
using System.Collections.Generic;
using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// load_pr_invocation_counts and mark_capped_block_for_forgiveness PullRequest <number> <item_repo> for RestBlocking
// (slice 124 of ~128 of #252). The counters are the shell's globals: whatever a load sets them to (0 and 0 first, then
// the tool's answer) is kept in RestState and handed back
internal static class RestBlockingCounters
{
    private const int MAX_DIGITS = 18;

    // load_pr_invocation_counts <number>: PR_INVOCATION_TOTAL and PR_INVOCATION_IDLE set, as _load_invocation_counts
    // sets them; false (bash's 2) after _state_tool_read's warning when the tool gave no answer
    public static bool LoadPrInvocationCounts(RestRun run)
    {
        RestState state = run.State;
        state.InvocationTotal = "0"u8.ToArray();
        state.InvocationIdle = "0"u8.ToArray();
        PullRequestRestRequest request = run.Request;
        (byte[] Output, int Status)? answer = run.StateRead(
            query: "invocations",
            options:
            [
                RestRun.Ascii("--session-dir"),
                request.SessionDirectory,
                RestRun.Ascii("--type"),
                RestRun.Ascii("PullRequest"),
                RestRun.Ascii("--id"),
                request.Number,
                RestRun.Ascii("--ctype"),
                request.CharacterType,
                RestRun.Ascii("--collate"),
                request.Collation,
            ]
        );

        if (answer is not { } read)
        {
            return false;
        }

        // "${state_tool_output% *}" and "${state_tool_output#* }"
        byte[] text = read.Output;
        int last = Array.LastIndexOf(array: text, value: (byte)' ');
        int first = Array.IndexOf(array: text, value: (byte)' ');
        state.InvocationTotal = last < 0 ? text : text[..last];
        state.InvocationIdle = first < 0 ? text : text[(first + 1)..];

        return true;
    }

    // mark_capped_block_for_forgiveness PullRequest <number> <item_repo>
    public static void MarkCappedForForgiveness(RestRun run)
    {
        if (!LoadPrInvocationCounts(run))
        {
            run.Warn([
                .. "Could not read the invocation counters of PullRequest #"u8,
                .. run.Request.Number.Span,
                .. " in "u8,
                .. run.Request.Repository.Span,
                .. ": the runaway-blocked marker is not written this time"u8,
            ]);

            return;
        }

        if (!Capped(run) || Marked(run))
        {
            return;
        }

        run.Warn([
            .. "Failed to write runaway-blocked marker for PullRequest #"u8,
            .. run.Request.Number.Span,
            .. " in "u8,
            .. run.Request.Repository.Span,
            .. ": invocation budget will not auto-reset once a human clears the Blocked label"u8,
        ]);
    }

    // { [ total -ge MAX_PR_TOTAL_INVOCATIONS ] || [ idle -ge MAX_PR_IDLE_INVOCATIONS ]; }: a side that is not a plain
    // number (bash's test would print its own error) is taken as not at its cap, a known difference
    private static bool Capped(RestRun run)
    {
        RestState state = run.State;
        bool total = AtLeast(value: state.InvocationTotal ?? [], cap: run.RequireLimits().MaxTotal.Span);

        return total || AtLeast(value: state.InvocationIdle ?? [], cap: run.Request.MaxIdle.Span);
    }

    // _state_tool_marked PullRequest <number> runaway-blocked: the tool's state mark, stdin /dev/null; its warning
    private static bool Marked(RestRun run)
    {
        run.Writes();
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            RestRun.Ascii("state"),
            RestRun.Ascii("mark"),
            RestRun.Ascii("--session-dir"),
            run.Request.SessionDirectory,
            RestRun.Ascii("--type"),
            RestRun.Ascii("PullRequest"),
            RestRun.Ascii("--id"),
            run.Request.Number,
            RestRun.Ascii("--kind"),
            RestRun.Ascii("runaway-blocked"),
        ];
        ChildOutput output = run.Tool(arguments: arguments, io: ShellIo.FromNull);

        if (output.Status == 0)
        {
            return true;
        }

        run.Warn(
            run.ToolText(
                " state mark failed (exit " + RestRun.Number(output.Status) + "); taking the state change as not made"
            )
        );

        return false;
    }

    private static bool AtLeast(ReadOnlySpan<byte> value, ReadOnlySpan<byte> cap)
    {
        return Number(text: value, number: out long count)
            && Number(text: cap, number: out long limit)
            && count >= limit;
    }

    // 1 to 18 ASCII digits, as bash's test reads them
    private static bool Number(ReadOnlySpan<byte> text, out long number)
    {
        if (text.Length is 0 or > MAX_DIGITS)
        {
            number = 0;

            return false;
        }

        return long.TryParse(
            utf8Text: text,
            style: NumberStyles.None,
            provider: CultureInfo.InvariantCulture,
            result: out number
        );
    }
}
