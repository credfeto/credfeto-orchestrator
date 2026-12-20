using System;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// main's stale-checkout check, run by the tool after the version line (slice 111 of ~119 of #252): only in a run the
// service unit started (ORCHESTRATOR_SELF_UPDATE_MANAGED set and not empty), it asks git commits-behind for how many
// commits the checkout the unit updates is behind origin/main. A count above 0 prints main's warning, sends the
// self-update-stale Discord notice as notify_discord_self_update_stale sent it and stops the run (main's exit 1); any
// other answer carries on, an inconclusive count never stops a run.
public sealed class StaleCheckout
{
    private const string MANAGED = "ORCHESTRATOR_SELF_UPDATE_MANAGED";

    private const string NOTICE_KEY = "self_update_stale";

    private readonly IBashLog _log;
    private readonly WebhookPoster _poster;
    private readonly IStartUpTools _tools;

    public StaleCheckout(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
        this._poster = new(tools: tools, log: log);
    }

    // true when the run carries on; false when the checkout is behind, having said so
    public async ValueTask<bool> RunAsync(
        StartUpValues values,
        EnvSettings settings,
        ReadOnlyMemory<byte> checkoutSha,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrEmpty(this._tools.Variable(MANAGED)))
        {
            return true;
        }

        byte[]? behind = await this.BehindAsync(values: values, cancellationToken: cancellationToken);

        if (behind is null)
        {
            return true;
        }

        await this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add("This checkout is "u8)
                .Add(behind)
                .Add(" commit(s) behind origin/main \u2014 the self-update step did not converge "u8)
                .Add("(see ai/local/debugging.instructions.md State Inventory #1)"u8)
                .ToArray()
        );
        await this.NoticeAsync(
            values: values,
            settings: settings,
            checkoutSha: checkoutSha,
            behind: behind,
            cancellationToken: cancellationToken
        );

        return false;
    }

    // behind_count=$(git_commits_behind ...) && [ "${behind_count}" -gt 0 ]: the count when both held, else null
    private async ValueTask<byte[]?> BehindAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        ToolAnswer answer = await this._tools.CommitsBehindAsync(
            repository: values.CheckoutDirectory,
            cancellationToken: cancellationToken
        );

        if (answer.Status is not (0 or 1 or 128 or 129))
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add(values.Command.Span)
                    .Add(" git commits-behind gave no answer (exit "u8)
                    .Add(Number(answer.Status))
                    .Add("); treating it as unreadable"u8)
                    .ToArray()
            );

            return null;
        }

        if (answer.Status != 0)
        {
            return null;
        }

        byte[] count = CommandSubstitution.Text(answer.Output.Span);

        return Ascii.IsValid(count) && BashTest.IsGreaterThanZero(Encoding.ASCII.GetString(count)) ? count : null;
    }

    // notify_discord_self_update_stale: silent without a webhook; at most one notice an hour per owner
    private async ValueTask NoticeAsync(
        StartUpValues values,
        EnvSettings settings,
        ReadOnlyMemory<byte> checkoutSha,
        byte[] behind,
        CancellationToken cancellationToken
    )
    {
        if (settings.WebhookUrl.IsEmpty)
        {
            return;
        }

        string stateFile = StateFile(values);
        long now = this._tools.Now();
        bool isFile = this._tools.IsRegularFile(stateFile);
        NoticeDecision decision = NoticeDedup.Decide(
            isRegularFile: isFile,
            firstLine: isFile ? this._tools.ReadFirstLine(stateFile) : [],
            now: now
        );

        if (decision == NoticeDecision.Ended)
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: Encoding.UTF8.GetBytes(
                    "Discord: the time in " + stateFile + " is not a number bash can read; not sending the notice"
                )
            );
        }

        if (decision != NoticeDecision.Send)
        {
            return;
        }

        ToolAnswer payload = await this.PayloadAsync(
            values: values,
            checkoutSha: checkoutSha,
            behind: behind,
            cancellationToken: cancellationToken
        );

        if (payload.Status != 0)
        {
            return;
        }

        if (
            await this._poster.PostAsync(
                payload: payload.Output,
                urlList: settings.WebhookUrl,
                values: values,
                settings: settings,
                cancellationToken: cancellationToken
            )
        )
        {
            this._tools.Record(
                directory: values.StateDirectory,
                path: stateFile,
                content: Encoding.ASCII.GetBytes(Number(now) + "\n")
            );
        }
    }

    // build_discord_self_update_stale_payload through _discord_payload_from_tool and payload=$(...): the payload with
    // its trailing newlines removed, or the two warnings and a status that is not 0
    private async ValueTask<ToolAnswer> PayloadAsync(
        StartUpValues values,
        ReadOnlyMemory<byte> checkoutSha,
        byte[] behind,
        CancellationToken cancellationToken
    )
    {
        byte[] title = Encoding.UTF8.GetBytes(
            values.Owner.Length == 0 ? "Self-Update Stale" : "Self-Update Stale [" + values.Owner + "]"
        );
        ToolAnswer answer = await this._tools.DiscordAsync(
            arguments:
            [
                "discord"u8.ToArray(),
                "payload"u8.ToArray(),
                "self-update-stale"u8.ToArray(),
                "--title"u8.ToArray(),
                title,
                "--head-sha"u8.ToArray(),
                checkoutSha,
                "--behind"u8.ToArray(),
                behind,
            ],
            cancellationToken: cancellationToken
        );

        if (answer.Status == 0)
        {
            return answer with { Output = CommandSubstitution.Text(answer.Output.Span) };
        }

        await this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add(values.Command.Span)
                .Add(" discord payload self-update-stale failed (exit "u8)
                .Add(Number(answer.Status))
                .Add(")"u8)
                .ToArray()
        );
        await this._log.WarnAsync(
            message: "Discord: failed to build self-update-stale payload"u8.ToArray(),
            cancellationToken: cancellationToken
        );

        return answer;
    }

    // _discord_dedup_state_file self_update_stale <owner>: <state dir>/.<key>_<owner, or _global>.state, every slash
    // in the owner made an underscore
    private static string StateFile(StartUpValues values)
    {
        string slug = values.Owner.Length == 0 ? "_global" : values.Owner.Replace(oldChar: '/', newChar: '_');

        return values.StateDirectory + "/." + NOTICE_KEY + "_" + slug + ".state";
    }

    private static byte[] Number(int value)
    {
        return Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture));
    }

    private static string Number(long value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
