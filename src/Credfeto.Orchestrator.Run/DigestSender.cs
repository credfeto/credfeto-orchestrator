using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// One owner's daily digest with the digest lock held (lib/state's send_daily_digest_under_lock, send_daily_digest_for_day,
// summarise_and_send_daily_digest and lib/discord's notify_discord_daily_digest), with their messages, for
// DigestRollover. Each state command is asked as _state_tool_read and _state_tool_write asked it (statuses 0 and 1 are
// answers to a read; any other is warned about and taken as no answer, or as a change not made) and read through
// $(...); the days are date's (GnuDate), and a day date cannot work out prints date's own line first.
internal sealed class DigestSender
{
    private readonly IBashLog _log;
    private readonly WebhookPoster _poster;
    private readonly DigestRollover _rollover;
    private readonly IStartUpTools _tools;

    public DigestSender(IStartUpTools tools, IBashLog log, WebhookPoster poster, DigestRollover rollover)
    {
        this._tools = tools;
        this._log = log;
        this._poster = poster;
        this._rollover = rollover;
    }

    // send_daily_digest_under_lock
    public async ValueTask RunAsync(
        string owner,
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        string prefix = "Daily digest for " + owner + ": ";
        string? today = OperatingSystem.IsLinux()
            ? GnuDate.Today(
                now: this._tools.Now(),
                timeZone: this._tools.Variable("TZ"),
                directory: this._tools.Variable("TZDIR")
            )
            : null;

        if (today is null)
        {
            await this._rollover.WarnAsync(
                prefix + "could not work out today's date, skipping the digest",
                cancellationToken
            );

            return;
        }

        DigestDay day = new(Owner: owner, Values: values, Settings: settings, Today: today);
        ToolAnswer? due = await this.DueAsync(day: day, cancellationToken: cancellationToken);

        if (due is null || due.Status != 0)
        {
            await this._rollover.WarnAsync(
                prefix
                    + (
                        due is null
                            ? "could not read the digest state for " + owner + ", skipping the digest this tick"
                            : "could not work out the day before " + today + ", skipping the digest"
                    ),
                cancellationToken
            );
            await this.PruneAsync(day: day, cancellationToken: cancellationToken);

            return;
        }

        string text = Encoding.UTF8.GetString(CommandSubstitution.Text(due.Output.Span));

        if (text.Length == 0)
        {
            return;
        }

        await this.DaysAsync(day: day, due: text, cancellationToken: cancellationToken);
        await this.PruneAsync(day: day, cancellationToken: cancellationToken);
    }

    // daily_digest_first_due_day
    private ValueTask<ToolAnswer?> DueAsync(DigestDay day, CancellationToken cancellationToken)
    {
        return this.ReadAsync(
            query: "digest-due",
            options:
            [
                "--state-dir",
                day.Values.StateDirectory,
                "--owner",
                day.Owner,
                "--today",
                day.Today,
                "--retention-days",
                day.Values.RetentionDays,
                "--ctype",
                this._rollover.Locale("LC_CTYPE"),
                "--collate",
                this._rollover.Locale("LC_COLLATE"),
            ],
            values: day.Values,
            cancellationToken: cancellationToken
        );
    }

    // From the first day due up to yesterday, each day's digest, stopping at the first that fails
    private async ValueTask DaysAsync(DigestDay day, string due, CancellationToken cancellationToken)
    {
        int newline = due.IndexOf('\n', StringComparison.Ordinal);
        string current = newline < 0 ? due : due[..newline];
        int catchUp = due.IndexOf(DigestRollover.CatchUp, StringComparison.Ordinal);

        if (catchUp >= 0)
        {
            await this._rollover.InfoAsync(
                "Daily digest for "
                    + day.Owner
                    + ": the last digest went out on "
                    + due[(catchUp + DigestRollover.CatchUp.Length)..]
                    + ", catching up from "
                    + current
                    + " only (SESSION_DENIALS_RETENTION_DAYS)",
                cancellationToken
            );
        }

        bool english = this._rollover.IsEnglishCollation();

        while (
            StateCollation.Compare(
                left: Encoding.UTF8.GetBytes(current),
                right: Encoding.UTF8.GetBytes(day.Today),
                english: english
            ) < 0
        )
        {
            if (!await this.ForDayAsync(day: day, current: current, cancellationToken: cancellationToken))
            {
                return;
            }

            string? next = await this.NextToAsync(day: current, before: false, cancellationToken: cancellationToken);

            if (next is null)
            {
                return;
            }

            current = next;
        }
    }

    // send_daily_digest_for_day: true when the day was sent (or had nothing to send) and the marker moved past it
    private async ValueTask<bool> ForDayAsync(DigestDay day, string current, CancellationToken cancellationToken)
    {
        string prefix = "Daily digest for " + day.Owner + ": ";
        string? before = await this.NextToAsync(day: current, before: true, cancellationToken: cancellationToken);

        if (before is null)
        {
            await this._rollover.WarnAsync(
                prefix + "could not work out the day before " + current + ", will retry on the next tick",
                cancellationToken
            );

            return false;
        }

        string? next = await this.NextToAsync(day: current, before: false, cancellationToken: cancellationToken);

        if (next is null)
        {
            await this._rollover.WarnAsync(
                prefix + "could not work out the day after " + current + ", will retry on the next tick",
                cancellationToken
            );

            return false;
        }

        string dayFile = day.Directory + "/session-denials." + current;
        string beforeFile = day.Directory + "/session-denials." + before;

        if (this._tools.IsRegularFile(dayFile) || this._tools.IsRegularFile(beforeFile))
        {
            if (
                !await this.SummariseAndSendAsync(
                    day: day,
                    current: current,
                    dayFile: dayFile,
                    beforeFile: beforeFile,
                    cancellationToken: cancellationToken
                )
            )
            {
                return false;
            }
        }
        else
        {
            await this._rollover.InfoAsync(
                prefix + "no session record for " + current + " or " + before + ", nothing to send",
                cancellationToken
            );
        }

        return await this.MoveMarkerAsync(day: day, next: next, cancellationToken: cancellationToken);
    }

    // save_daily_digest_marker: false, warned about, when the marker was not written
    private async ValueTask<bool> MoveMarkerAsync(DigestDay day, string next, CancellationToken cancellationToken)
    {
        if (
            await this.WriteAsync(
                command: "save-digest-marker",
                options: ["--state-dir", day.Values.StateDirectory, "--owner", day.Owner, "--day", next],
                values: day.Values,
                cancellationToken: cancellationToken
            )
        )
        {
            return true;
        }

        await this._rollover.WarnAsync(
            "Failed to write the daily digest marker "
                + day.Directory
                + "/last-digest-sent: the digest may be sent again, stopping here until the next tick",
            cancellationToken
        );

        return false;
    }

    // summarise_and_send_daily_digest
    private async ValueTask<bool> SummariseAndSendAsync(
        DigestDay day,
        string current,
        string dayFile,
        string beforeFile,
        CancellationToken cancellationToken
    )
    {
        string prefix = "Daily digest for " + day.Owner + ": ";
        string? summary = await this.SummaryAsync(
            file: dayFile,
            values: day.Values,
            cancellationToken: cancellationToken
        );

        if (summary is null)
        {
            await this._rollover.WarnAsync(
                prefix + "failed to summarise " + dayFile + ", will retry on the next tick",
                cancellationToken
            );

            return false;
        }

        string? previous = await this.SummaryAsync(
            file: beforeFile,
            values: day.Values,
            cancellationToken: cancellationToken
        );

        if (previous is null)
        {
            await this._rollover.WarnAsync(
                prefix + "failed to summarise " + beforeFile + ", will retry on the next tick",
                cancellationToken
            );

            return false;
        }

        if (
            await this.NotifyAsync(
                day: day,
                current: current,
                summary: summary,
                previous: previous,
                cancellationToken: cancellationToken
            )
        )
        {
            return true;
        }

        await this._rollover.WarnAsync(
            prefix + "sending the digest for " + current + " failed, will retry on the next tick",
            cancellationToken
        );

        return false;
    }

    // summarise_session_denials_day through $(...): the summary when the tool answered 0, else null
    private async ValueTask<string?> SummaryAsync(
        string file,
        StartUpValues values,
        CancellationToken cancellationToken
    )
    {
        ToolAnswer? answer = await this.ReadAsync(
            query: "session-denials-summary",
            options: ["--file", file],
            values: values,
            cancellationToken: cancellationToken
        );

        return answer is { Status: 0 } ? Encoding.UTF8.GetString(CommandSubstitution.Text(answer.Output.Span)) : null;
    }

    // notify_discord_daily_digest: true when there is no webhook or the post went out
    private async ValueTask<bool> NotifyAsync(
        DigestDay day,
        string current,
        string summary,
        string previous,
        CancellationToken cancellationToken
    )
    {
        ReadOnlyMemory<byte> webhook = DigestRollover.Webhook(day.Settings);

        if (webhook.IsEmpty)
        {
            return true;
        }

        ToolAnswer? payload = await this.PayloadAsync(
            day: day,
            current: current,
            summary: summary,
            previous: previous,
            cancellationToken: cancellationToken
        );

        if (payload is null)
        {
            return false;
        }

        if (
            await this._poster.PostAsync(
                payload: CommandSubstitution.Text(payload.Output.Span),
                urlList: webhook,
                values: day.Values,
                settings: day.Settings,
                cancellationToken: cancellationToken
            )
        )
        {
            return true;
        }

        await this._rollover.WarnAsync(
            "Discord daily digest notification failed: will retry on the next run",
            cancellationToken
        );

        return false;
    }

    // build_discord_daily_digest_payload through _discord_payload_from_tool: null, with both warnings, when it failed
    private async ValueTask<ToolAnswer?> PayloadAsync(
        DigestDay day,
        string current,
        string summary,
        string previous,
        CancellationToken cancellationToken
    )
    {
        ToolAnswer payload = await this._tools.DiscordAsync(
            arguments:
            [
                .. new[]
                {
                    "discord",
                    "payload",
                    "daily-digest",
                    "--owner",
                    day.Owner,
                    "--day",
                    current,
                    "--summary",
                    summary.Length == 0 ? "null" : summary,
                    "--previous",
                    previous.Length == 0 ? "null" : previous,
                }.Select(static argument => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(argument)),
            ],
            cancellationToken: cancellationToken
        );

        if (payload.Status != 0)
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add(day.Values.Command.Span)
                    .Add(" discord payload daily-digest failed (exit "u8)
                    .Add(Encoding.ASCII.GetBytes(DigestRollover.Status(payload.Status)))
                    .Add(")"u8)
                    .ToArray()
            );
            await this._rollover.WarnAsync("Discord: failed to build daily digest payload", cancellationToken);

            return null;
        }

        return payload;
    }

    // prune_session_denials_files: a failure is only warned about
    private async ValueTask PruneAsync(DigestDay day, CancellationToken cancellationToken)
    {
        _ = await this.WriteAsync(
            command: "prune-session-denials",
            options:
            [
                "--state-dir",
                day.Values.StateDirectory,
                "--owner",
                day.Owner,
                "--today",
                day.Today,
                "--retention-days",
                day.Values.RetentionDays,
            ],
            values: day.Values,
            cancellationToken: cancellationToken
        );
    }

    // date_days_before day 1 (before) or date_days_after day 1: what date prints, or null after date's own line
    private async ValueTask<string?> NextToAsync(string day, bool before, CancellationToken cancellationToken)
    {
        string? printed = null;

        try
        {
            printed = !OperatingSystem.IsLinux()
                ? null
                : StateCalendar.DayNextTo(
                    day: day,
                    before: before,
                    timeZone: this._tools.Variable("TZ"),
                    directory: this._tools.Variable("TZDIR")
                );
        }
        catch (StateRefusedException)
        {
            printed = null;
        }

        if (printed is null)
        {
            await this._log.ErrorTextAsync(
                text: GnuMessages.InvalidDate(
                    day: Encoding.UTF8.GetBytes(day),
                    before: before,
                    utf8: this._rollover.IsUtf8()
                ),
                cancellationToken: cancellationToken
            );
        }

        return printed;
    }

    // _state_tool_read: the answer when the tool exited 0 or 1; else null, warned about
    private async ValueTask<ToolAnswer?> ReadAsync(
        string query,
        IReadOnlyList<string> options,
        StartUpValues values,
        CancellationToken cancellationToken
    )
    {
        ToolAnswer answer = await this._tools.StateAsync(
            arguments: ["state", query, .. options],
            cancellationToken: cancellationToken
        );

        if (answer.Status is 0 or 1)
        {
            return answer;
        }

        await this.FailedAsync(
            values: values,
            command: query,
            status: answer.Status,
            outcome: "; taking its answer as unknown"u8.ToArray(),
            cancellationToken: cancellationToken
        );

        return null;
    }

    // _state_tool_write: true when the tool exited 0; what it printed passes through to stdout
    private async ValueTask<bool> WriteAsync(
        string command,
        IReadOnlyList<string> options,
        StartUpValues values,
        CancellationToken cancellationToken
    )
    {
        ToolAnswer answer = await this._tools.StateAsync(
            arguments: ["state", command, .. options],
            cancellationToken: cancellationToken
        );

        if (!answer.Output.IsEmpty)
        {
            await this._log.OutputTextAsync(text: answer.Output, cancellationToken: cancellationToken);
        }

        if (answer.Status == 0)
        {
            return true;
        }

        await this.FailedAsync(
            values: values,
            command: command,
            status: answer.Status,
            outcome: "; taking the state change as not made"u8.ToArray(),
            cancellationToken: cancellationToken
        );

        return false;
    }

    private ValueTask FailedAsync(
        StartUpValues values,
        string command,
        int status,
        byte[] outcome,
        CancellationToken cancellationToken
    )
    {
        return this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add(values.Command.Span)
                .Add(" state "u8)
                .Add(Encoding.UTF8.GetBytes(command))
                .Add(" failed (exit "u8)
                .Add(Encoding.ASCII.GetBytes(DigestRollover.Status(status)))
                .Add(")"u8)
                .Add(outcome)
                .ToArray()
        );
    }
}
