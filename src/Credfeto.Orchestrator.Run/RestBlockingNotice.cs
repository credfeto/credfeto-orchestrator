using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// notify_discord_blocked_item PullRequest <number> <reason> for RestBlockingLabel (slice 124 of ~128 of #252), the
// reason given: the blocked pull-request webhooks (as _discord_webhook_for blocked_pr resolved them), the marker that
// latches it, gh pr view of the title, labels and comments, the tool's field reads and slices, priority_for_labels,
// board_substatus_for_item, the payload, the post, then mkdir -p and the marker
internal static class RestBlockingNotice
{
    public static void Notify(RestRun run, byte[] reason)
    {
        ReadOnlyMemory<byte> webhooks = run.Request.BlockedWebhooks;

        if (webhooks.IsEmpty)
        {
            return;
        }

        byte[] marker =
        [
            .. run.Request.SessionDirectory.Span,
            .. "/PullRequest_"u8,
            .. run.Request.Number.Span,
            .. ".blocked"u8,
        ];

        if (run.Tools.IsRegularFile(marker))
        {
            return;
        }

        byte[] item = ItemJson(run);
        byte[] title = RestDiscord.ItemField(run: run, field: "title", json: item, quiet: true);
        byte[] named = title.Length > 0 ? title : [.. "PullRequest #"u8, .. run.Request.Number.Span];
        byte[] sliced = RestDiscord.Slice(run: run, length: "240", text: named);
        byte[] labels = RestDiscord.ItemField(run: run, field: "labels", json: item, quiet: true);
        byte[] listed = labels.Length > 0 ? labels : "[]"u8.ToArray();
        byte[] priority = Priority(run: run, labels: listed);
        byte[] substatus = RestBoard.Substatus(run);
        byte[] cut = RestDiscord.Slice(run: run, length: "900", text: reason);
        IReadOnlyList<ReadOnlyMemory<byte>> options = Options(
            run: run,
            title: sliced,
            priority: priority,
            substatus: substatus,
            reason: cut
        );
        byte[]? payload = run.DiscordPayload(kind: "blocked-item", options: options);

        if (payload is null)
        {
            run.Warn([.. "Discord: failed to build blocked payload for PullRequest #"u8, .. run.Request.Number.Span]);

            return;
        }

        _ = RestDiscord.Post(run: run, payload: payload, urlList: webhooks);
        RestDiscord.MakeDirectoryQuietly(run: run, directory: run.Request.SessionDirectory);
        _ = run.Tools.WriteFile(path: marker, content: "blocked\n"u8);
    }

    // $(gh pr view <number> --repo "${REPO_FULL}" --json title,labels,comments 2>/dev/null)
    private static byte[] ItemJson(RestRun run)
    {
        ChildOutput output = run.GitHub(
            arguments:
            [
                RestRun.Ascii("pr"),
                RestRun.Ascii("view"),
                run.Request.Number,
                RestRun.Ascii("--repo"),
                run.Request.RepositoryFull,
                RestRun.Ascii("--json"),
                RestRun.Ascii("title,labels,comments"),
            ],
            io: ShellIo.ReadQuietly
        );

        return CommandSubstitution.Text(output.Output.Span);
    }

    // $(priority_for_labels <labels>): the tool's answer when it answered 0, else Undefined
    private static byte[] Priority(RestRun run, byte[] labels)
    {
        (byte[] Output, int Status)? answer = run.ChecksText(query: "priority-for-labels", input: labels, options: []);

        return answer is { Status: 0 } read ? CommandSubstitution.Text(read.Output) : "Undefined"u8.ToArray();
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Options(
        RestRun run,
        byte[] title,
        byte[] priority,
        byte[] substatus,
        byte[] reason
    )
    {
        return
        [
            RestRun.Ascii("--title"),
            (byte[])[.. "Blocked: "u8, .. title],
            RestRun.Ascii("--url"),
            RestDiscord.Url(run),
            RestRun.Ascii("--repository"),
            run.Request.RepositoryFull,
            RestRun.Ascii("--type"),
            RestRun.Ascii("PullRequest"),
            RestRun.Ascii("--priority"),
            priority,
            RestRun.Ascii("--substatus"),
            substatus,
            RestRun.Ascii("--reason"),
            reason,
        ];
    }
}
