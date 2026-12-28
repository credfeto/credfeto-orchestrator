using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// apply_blocked_label_with_reason PullRequest <number> <item_repo> <reason> for RestBlocking (slice 124 of ~128 of
// #252): apply_blocked_label (gh pr edit --add-label Blocked, the live label read into grep -q, gh label create after
// the first miss, the warning after the second), then on success the reason as a comment and
// mark_capped_block_for_forgiveness, and the blocked notice with the reason either way
internal static class RestBlockingLabel
{
    // Whether the label was confirmed (the function's status 0)
    public static bool ApplyWithReason(RestRun run, byte[] reason)
    {
        bool applied = Apply(run);

        if (applied)
        {
            IReadOnlyList<ReadOnlyMemory<byte>> comment = PullRequest(
                run: run,
                verb: "comment",
                more: [RestRun.Ascii("--body"), reason]
            );
            _ = run.GitHub(arguments: comment, io: ShellIo.Quietly);
            RestBlockingCounters.MarkCappedForForgiveness(run);
        }

        RestBlockingNotice.Notify(run: run, reason: reason);

        return applied;
    }

    // apply_blocked_label PullRequest <number> <item_repo>
    private static bool Apply(RestRun run)
    {
        for (int attempt = 1; attempt <= 2; ++attempt)
        {
            run.Writes();
            IReadOnlyList<ReadOnlyMemory<byte>> edit = PullRequest(
                run: run,
                verb: "edit",
                more: [RestRun.Ascii("--add-label"), RestRun.Ascii("Blocked")]
            );
            _ = run.GitHub(arguments: edit, io: ShellIo.Silently);

            if (IsBlockedLive(run))
            {
                return true;
            }

            if (attempt == 1)
            {
                _ = run.GitHub(arguments: CreateLabel(run), io: ShellIo.Silently);
            }
        }

        run.Warn([
            .. "Failed to verify Blocked label on PullRequest #"u8,
            .. run.Request.Number.Span,
            .. " in "u8,
            .. run.Request.Repository.Span,
            .. " after retry"u8,
        ]);

        return false;
    }

    // _live_item_blocked_label_status ... | grep -q '^true$': the tool's github-api read (gh's before #2348), its stderr
    // /dev/null, the status grep's
    private static bool IsBlockedLive(RestRun run)
    {
        RestPlan plan = run.Plan;
        IReadOnlyList<ReadOnlyMemory<byte>> view = PullRequest(
            run: run,
            verb: "view",
            more:
            [
                RestRun.Ascii("--json"),
                RestRun.Ascii("labels"),
                RestRun.Ascii("--jq"),
                RestRun.Ascii("[.labels[].name] | index(\"Blocked\") != null"),
            ]
        );
        IReadOnlyList<ReadOnlyMemory<byte>> grep =
        [
            RestRun.Ascii("grep"),
            RestRun.Ascii("-q"),
            RestRun.Ascii("^true$"),
        ];
        int status = run.Tools.Pipeline(
            left: plan.Command,
            leftArguments: run.GitHubArguments(view),
            leftEnvironment: run.GitHubEnvironment(),
            right: plan.Grep,
            rightArguments: grep,
            rightEnvironment: run.Environment(plan.Grep)
        );

        return status == 0;
    }

    // label create Blocked --repo <item_repo> --color d73a4a --description "Needs human attention"
    private static IReadOnlyList<ReadOnlyMemory<byte>> CreateLabel(RestRun run)
    {
        return
        [
            RestRun.Ascii("label"),
            RestRun.Ascii("create"),
            RestRun.Ascii("Blocked"),
            RestRun.Ascii("--repo"),
            run.Request.Repository,
            RestRun.Ascii("--color"),
            RestRun.Ascii("d73a4a"),
            RestRun.Ascii("--description"),
            RestRun.Ascii("Needs human attention"),
        ];
    }

    // pr <verb> <number> --repo <item_repo> <more>...
    private static IReadOnlyList<ReadOnlyMemory<byte>> PullRequest(
        RestRun run,
        string verb,
        IReadOnlyList<ReadOnlyMemory<byte>> more
    )
    {
        return
        [
            RestRun.Ascii("pr"),
            RestRun.Ascii(verb),
            run.Request.Number,
            RestRun.Ascii("--repo"),
            run.Request.Repository,
            .. more,
        ];
    }
}
