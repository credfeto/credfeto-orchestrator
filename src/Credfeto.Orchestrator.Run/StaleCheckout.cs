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
    private readonly DedupNotice _notice;
    private readonly IStartUpTools _tools;

    public StaleCheckout(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
        this._notice = new(tools: tools, log: log);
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

        byte[]? behind = await this.BehindAsync(
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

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
    private async ValueTask<byte[]?> BehindAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        ToolAnswer answer = await this._tools.CommitsBehindAsync(
            values: values,
            settings: settings,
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

    // notify_discord_self_update_stale: at most one notice an hour per owner (DedupNotice); bash's arithmetic failing
    // on the recorded time ended main, as the stale check ends the run anyway
    private async ValueTask NoticeAsync(
        StartUpValues values,
        EnvSettings settings,
        ReadOnlyMemory<byte> checkoutSha,
        byte[] behind,
        CancellationToken cancellationToken
    )
    {
        byte[] title = Encoding.UTF8.GetBytes(
            values.Owner.Length == 0 ? "Self-Update Stale" : "Self-Update Stale [" + values.Owner + "]"
        );
        _ = await this._notice.SendAsync(
            request: new(
                Values: values,
                Settings: settings,
                StateFile: DedupNotice.StateFile(values: values, key: NOTICE_KEY, owner: values.Owner),
                Kind: "self-update-stale",
                Name: "self-update-stale",
                Options:
                [
                    "--title"u8.ToArray(),
                    title,
                    "--head-sha"u8.ToArray(),
                    checkoutSha,
                    "--behind"u8.ToArray(),
                    behind,
                ]
            ),
            cancellationToken: cancellationToken
        );
    }

    private static byte[] Number(int value)
    {
        return Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture));
    }
}
