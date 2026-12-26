using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// lib/discord's shared pieces on the rest of the pull-request path (slice 124 of ~128 of #252): _discord_post,
// _discord_send_and_record, _discord_dedup_state_file, build_item_url, discord_item_field and discord_text_slice, each
// as bash runs it for RestNotices and RestBlockingNotice. A webhook URL is only ever an argument of curl: never
// printed, logged or handed back
internal static class RestDiscord
{
    // _discord_post <payload> <url_list>: curl to each word of the list, its stdout and stderr /dev/null; a failure
    // warned about by position when there is more than one, never by its URL; whether any target accepted it
    public static bool Post(RestRun run, ReadOnlyMemory<byte> payload, ReadOnlyMemory<byte> urlList)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> urls = WebhookPoster.Split(urlList);
        int delivered = 0;

        for (int position = 1; position <= urls.Count; ++position)
        {
            run.Writes();
            IReadOnlyList<ReadOnlyMemory<byte>> arguments = CurlArguments(payload: payload, url: urls[position - 1]);
            ChildOutput output = run.Run(path: run.Plan.Curl, arguments: arguments, io: ShellIo.Silently);

            if (output.Status == 0)
            {
                ++delivered;

                continue;
            }

            string target =
                urls.Count > 1 ? " (target " + Text(position) + " of " + Text(urls.Count) + ")" : string.Empty;
            run.Warn(Encoding.ASCII.GetBytes("Discord webhook notification failed" + target));
        }

        return delivered > 0;
    }

    // _discord_send_and_record <payload> <state_file> <value> <url_list>: posted, then on success mkdir -p
    // ORCHESTRATOR_STATE_DIR 2>/dev/null and the value and a newline written to the state file (a write bash fails on
    // prints bash's own error, which this does not: a known difference)
    public static void SendAndRecord(
        RestRun run,
        ReadOnlyMemory<byte> payload,
        ReadOnlySpan<byte> stateFile,
        ReadOnlySpan<byte> value,
        ReadOnlyMemory<byte> urlList
    )
    {
        if (!Post(run: run, payload: payload, urlList: urlList))
        {
            return;
        }

        MakeDirectoryQuietly(run: run, directory: run.Request.StateDirectory);
        _ = run.Tools.WriteFile(path: stateFile, content: [.. value, (byte)'\n']);
    }

    // mkdir -p <directory> 2>/dev/null || true
    public static void MakeDirectoryQuietly(RestRun run, ReadOnlyMemory<byte> directory)
    {
        run.Writes();
        _ = run.Run(
            path: run.Plan.MakeDirectory,
            arguments: [RestRun.Ascii("mkdir"), RestRun.Ascii("-p"), directory],
            io: ShellIo.Quietly
        );
    }

    // _discord_dedup_state_file <key> "${REPO_FULL}/<number>": ORCHESTRATOR_STATE_DIR/.<key>_<owner, each / a _>.state
    public static byte[] StateFile(RestRun run, string key)
    {
        byte[] owner = [.. run.Request.RepositoryFull.Span, (byte)'/', .. run.Request.Number.Span];

        for (int i = 0; i < owner.Length; ++i)
        {
            if (owner[i] == (byte)'/')
            {
                owner[i] = (byte)'_';
            }
        }

        return
        [
            .. run.Request.StateDirectory.Span,
            .. "/."u8,
            .. Encoding.ASCII.GetBytes(key),
            (byte)'_',
            .. owner,
            .. ".state"u8,
        ];
    }

    // build_item_url PullRequest <number>
    public static byte[] Url(RestRun run)
    {
        return
        [
            .. "https://github.com/"u8,
            .. run.Request.RepositoryFull.Span,
            .. "/pull/"u8,
            .. run.Request.Number.Span,
        ];
    }

    // $(discord_item_field <field> <json>), quiet for the caller's 2>/dev/null: empty when the tool failed
    public static byte[] ItemField(RestRun run, string field, ReadOnlyMemory<byte> json, bool quiet)
    {
        return run.DiscordText(
            command: "item-field",
            options: [RestRun.Ascii("--field"), RestRun.Ascii(field)],
            text: json,
            quiet: quiet
        ) ?? [];
    }

    // $(discord_text_slice <length> <text> 2>/dev/null): empty when the tool failed
    public static byte[] Slice(RestRun run, string length, ReadOnlyMemory<byte> text)
    {
        return run.DiscordText(
            command: "slice",
            options: [RestRun.Ascii("--max-length"), RestRun.Ascii(length)],
            text: text,
            quiet: true
        ) ?? [];
    }

    // read -r <name> < <file> 2>/dev/null of a regular file: its first line, NULs dropped, IFS white space trimmed
    public static byte[] FirstWord(RestRun run, ReadOnlySpan<byte> file)
    {
        byte[] line = run.Tools.ReadFirstLine(file) ?? [];

        return line.AsSpan().Trim(" \t\n"u8).ToArray();
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> CurlArguments(
        ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> url
    )
    {
        return
        [
            RestRun.Ascii("curl"),
            RestRun.Ascii("--silent"),
            RestRun.Ascii("--fail"),
            RestRun.Ascii("--max-time"),
            RestRun.Ascii("5"),
            RestRun.Ascii("-H"),
            RestRun.Ascii("Content-Type: application/json"),
            RestRun.Ascii("-d"),
            payload,
            url,
        ];
    }

    private static string Text(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
