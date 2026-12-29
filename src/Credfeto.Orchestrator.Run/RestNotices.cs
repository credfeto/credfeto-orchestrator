using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/discord's notices on the rest of the pull-request path for PullRequestRest (slice 124 of ~128 of #252):
// notify_discord_pr_waiting (notify_discord_work_item's waiting notice and its content-hash latch) and
// notify_discord_pr_needs_approval (its hourly dedup)
internal static class RestNotices
{
    // notify_discord_work_item's grey, for a pull request parked waiting
    private const string WAITING_COLOR = "9807270";

    // notify_discord_pr_waiting <number> "${pr_json}" "${item_priority}" <progress>
    public static async ValueTask WaitingAsync(RestRun run, string progress, CancellationToken cancellationToken)
    {
        (byte[] title, byte[] branch) = WaitingFields(run);
        byte[] comments = RestDiscord.ItemField(run: run, field: "comments", json: run.State.Json, quiet: false);

        if (run.Request.WorkItemWebhooks.IsEmpty)
        {
            return;
        }

        byte[] raw = RestBoard.Substatus(run);
        string status = RestBoard.CoarseStatus(raw);
        byte[] substatus = await RestNoticesRounds.EnrichAsync(
            run: run,
            substatus: raw,
            branch: branch,
            comments: comments,
            cancellationToken: cancellationToken
        );
        string priority = RestBoard.PriorityName(run.Request.Priority.Span);
        IReadOnlyList<ReadOnlyMemory<byte>> options = WorkItemOptions(
            run: run,
            title: title,
            status: status,
            substatus: substatus,
            priority: priority,
            progress: progress
        );
        byte[]? payload = run.DiscordPayload(kind: "work-item", options: options);

        if (payload is null)
        {
            run.Warn([.. "Discord: failed to build payload for PullRequest #"u8, .. run.Request.Number.Span]);

            return;
        }

        byte[] content =
        [
            .. substatus,
            (byte)'\n',
            .. Encoding.UTF8.GetBytes(progress),
            (byte)'\n',
            .. Encoding.ASCII.GetBytes(priority),
        ];
        SendUnlessSent(run: run, payload: payload, content: content);
    }

    // The waiting notice's dedup: the hash of what it shows, sent and recorded unless the state file holds that hash
    private static void SendUnlessSent(RestRun run, byte[] payload, byte[] content)
    {
        byte[]? hash = RestDiscordHash.Of(run: run, content: content);

        if (hash is null)
        {
            run.Warn("Discord: failed to hash waiting notification for dedup"u8);

            return;
        }

        byte[] stateFile = RestDiscord.StateFile(run: run, key: "work_item_waiting");

        if (
            run.Tools.IsRegularFile(stateFile)
            && RestDiscord.FirstWord(run: run, file: stateFile).AsSpan().SequenceEqual(hash)
        )
        {
            return;
        }

        RestDiscord.SendAndRecord(
            run: run,
            payload: payload,
            stateFile: stateFile,
            value: hash,
            urlList: run.Request.WorkItemWebhooks
        );
    }

    // notify_discord_pr_needs_approval <number> "${pr_json}"
    public static void NeedsApproval(RestRun run)
    {
        ReadOnlyMemory<byte> webhooks = run.Request.ApprovalWebhooks;

        if (webhooks.IsEmpty)
        {
            return;
        }

        byte[] stateFile = RestDiscord.StateFile(run: run, key: "pr_needs_approval");
        byte[] now = run.Now();

        if (!RestNoticesDedup.Allowed(run: run, stateFile: stateFile, now: now))
        {
            return;
        }

        byte[] title = RestDiscord.ItemField(run: run, field: "title", json: run.State.Json, quiet: true);
        byte[] named = title.Length > 0 ? title : [.. "PullRequest #"u8, .. run.Request.Number.Span];
        byte[] sliced = RestDiscord.Slice(run: run, length: "240", text: named);
        byte[]? payload = run.DiscordPayload(
            kind: "pr-needs-approval",
            options:
            [
                RestRun.Ascii("--title"),
                (byte[])[.. "Needs Approval: "u8, .. sliced],
                RestRun.Ascii("--url"),
                RestDiscord.Url(run),
                RestRun.Ascii("--repository"),
                run.Request.RepositoryFull,
            ]
        );

        if (payload is null)
        {
            run.Warn([.. "Discord: failed to build pr-needs-approval payload for PR #"u8, .. run.Request.Number.Span]);

            return;
        }

        RestDiscord.SendAndRecord(run: run, payload: payload, stateFile: stateFile, value: now, urlList: webhooks);
    }

    // IFS=$'\t' read -r title branch_name < <(discord_item_field waiting-fields "${pr_json}"): the tool in the
    // process substitution, its first line split at the tabs (IFS white space: those at either end dropped, a run of
    // them one separator)
    private static (byte[] Title, byte[] Branch) WaitingFields(RestRun run)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            RestRun.Ascii("discord"),
            RestRun.Ascii("item-field"),
            RestRun.Ascii("--field"),
            RestRun.Ascii("waiting-fields"),
        ];
        ChildOutput output = run.WithHereString(
            content: run.State.Json,
            run: io => run.Tool(arguments: arguments, io: io with { Asynchronous = true }),
            output: ShellOutput.Capture,
            errors: ShellErrors.Inherit
        );

        if (output.Status != 0)
        {
            run.Warn(run.ToolText(" discord item-field failed (exit " + RestRun.Number(output.Status) + ")"));

            return ([], []);
        }

        byte[] text = RestRun.DropNul(output.Output.Span);
        int newline = Array.IndexOf(array: text, value: (byte)'\n');
        ReadOnlySpan<byte> line = (newline < 0 ? text : text[..newline]).AsSpan().Trim((byte)'\t');
        int tab = line.IndexOf((byte)'\t');

        if (tab < 0)
        {
            return (line.ToArray(), Array.Empty<byte>());
        }

        return (line[..tab].ToArray(), line[tab..].TrimStart((byte)'\t').ToArray());
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> WorkItemOptions(
        RestRun run,
        byte[] title,
        string status,
        byte[] substatus,
        string priority,
        string progress
    )
    {
        return
        [
            RestRun.Ascii("--color"),
            RestRun.Ascii(WAITING_COLOR),
            RestRun.Ascii("--title"),
            title,
            RestRun.Ascii("--url"),
            RestDiscord.Url(run),
            RestRun.Ascii("--repository"),
            run.Request.RepositoryFull,
            RestRun.Ascii("--type"),
            RestRun.Ascii("PullRequest"),
            RestRun.Ascii("--status"),
            RestRun.Ascii(status),
            RestRun.Ascii("--substatus"),
            substatus,
            RestRun.Ascii("--priority"),
            RestRun.Ascii(priority),
            RestRun.Ascii("--progress"),
            Encoding.UTF8.GetBytes(progress),
            RestRun.Ascii("--overall"),
            Array.Empty<byte>(),
        ];
    }
}
