using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// A start-up check's Discord notice as lib/discord's notify_discord_* sent it (slices 111 and 112 of ~120 of #252):
// silent without DISCORD_WEBHOOK_URL; at most one an hour per state file (_discord_dedup_allowed, NoticeDedup); the
// payload built by `discord payload <kind>` through _discord_payload_from_tool and $(...); posted by _discord_post
// (WebhookPoster); the time recorded in the state file only when a target accepted it (_discord_send_and_record).
public sealed class DedupNotice
{
    private readonly IBashLog _log;
    private readonly WebhookPoster _poster;
    private readonly IStartUpTools _tools;

    public DedupNotice(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
        this._poster = new(tools: tools, log: log);
    }

    // _discord_dedup_state_file <key> [owner]: <state dir>/.<key>_<owner, or _global>.state, every slash in the owner
    // made an underscore
    public static string StateFile(StartUpValues values, string key, string owner)
    {
        string slug = owner.Length == 0 ? "_global" : owner.Replace(oldChar: '/', newChar: '_');

        return values.StateDirectory + "/." + key + "_" + slug + ".state";
    }

    // Ended when the recorded time is one bash's arithmetic failed on, which ended oneshot's main: nothing is sent and
    // the caller stops the run; else Send (whether or not it went) or Suppressed
    public async ValueTask<NoticeDecision> SendAsync(DedupNoticeRequest request, CancellationToken cancellationToken)
    {
        if (request.Settings.WebhookUrl.IsEmpty)
        {
            return NoticeDecision.Suppressed;
        }

        long now = this._tools.Now();
        bool isFile = this._tools.IsRegularFile(request.StateFile);
        NoticeDecision decision = NoticeDedup.Decide(
            isRegularFile: isFile,
            firstLine: isFile ? this._tools.ReadFirstLine(request.StateFile) : [],
            now: now
        );

        if (decision == NoticeDecision.Ended)
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: Encoding.UTF8.GetBytes(
                    "Discord: the time in "
                        + request.StateFile
                        + " is not a number bash can read; not sending the notice"
                )
            );
        }

        if (decision != NoticeDecision.Send)
        {
            return decision;
        }

        ToolAnswer payload = await this.PayloadAsync(request: request, cancellationToken: cancellationToken);

        if (
            payload.Status == 0
            && await this._poster.PostAsync(
                payload: payload.Output,
                urlList: request.Settings.WebhookUrl,
                values: request.Values,
                settings: request.Settings,
                cancellationToken: cancellationToken
            )
        )
        {
            this._tools.Record(
                directory: request.Values.StateDirectory,
                path: request.StateFile,
                content: Encoding.ASCII.GetBytes(now.ToString(CultureInfo.InvariantCulture) + "\n")
            );
        }

        return decision;
    }

    // The payload with its trailing newlines removed, or the two warnings and a status that is not 0
    private async ValueTask<ToolAnswer> PayloadAsync(DedupNoticeRequest request, CancellationToken cancellationToken)
    {
        List<ReadOnlyMemory<byte>> arguments =
        [
            "discord"u8.ToArray(),
            "payload"u8.ToArray(),
            Encoding.ASCII.GetBytes(request.Kind),
            .. request.Options,
        ];
        ToolAnswer answer = await this._tools.DiscordAsync(arguments: arguments, cancellationToken: cancellationToken);

        if (answer.Status == 0)
        {
            return answer with { Output = CommandSubstitution.Text(answer.Output.Span) };
        }

        await this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add(request.Values.Command.Span)
                .Add(" discord payload "u8)
                .Add(Encoding.ASCII.GetBytes(request.Kind))
                .Add(" failed (exit "u8)
                .Add(Encoding.ASCII.GetBytes(answer.Status.ToString(CultureInfo.InvariantCulture)))
                .Add(")"u8)
                .ToArray()
        );
        await this._log.WarnAsync(
            message: Encoding.ASCII.GetBytes("Discord: failed to build " + request.Name + " payload"),
            cancellationToken: cancellationToken
        );

        return answer;
    }
}
