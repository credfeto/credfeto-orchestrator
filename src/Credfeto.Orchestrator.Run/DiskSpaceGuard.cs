using System;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// main's disk-space guard, run by the tool after the cgroup leaf (slice 113 of ~120 of #252), with its messages:
// check_disk_space asks disk_space_available_kb (the tool's config disk-space --work "${WORK:-}" --home "${HOME:-}",
// through $(...)); no number warns and carries on, at least MIN_DISK_SPACE_KB carries on; below it,
// notify_discord_low_disk_space (which asks for the space again, only with a webhook) sends the low-disk-space notice,
// main warns and the run ends with status 0, the tick skipped. A config disk-space that gives no answer, or prints
// anything but digits, dies as disk_space_available_kb died, and the run ends with status 1.
public sealed class DiskSpaceGuard
{
    // lib/globals' MIN_DISK_SPACE_KB, 10 GiB
    public const long MinimumKibibytes = 10L * 1024 * 1024;

    private const string LOW_DISK_SPACE = "low-disk-space";

    private const string NOTICE_KEY = "low_disk_space";

    private const int SKIPPED = 0;

    private const int DIED = 1;

    private readonly IBashLog _log;
    private readonly DedupNotice _notice;
    private readonly IStartUpTools _tools;

    public DiskSpaceGuard(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
        this._notice = new(tools: tools, log: log);
    }

    // null when the run carries on, else the status it ends with, having said why
    public async ValueTask<int?> RunAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        byte[]? available = await this.AvailableAsync(values: values, cancellationToken: cancellationToken);

        if (available is null)
        {
            return DIED;
        }

        if (available.Length == 0)
        {
            await this._log.WarnAsync(
                message: "Could not determine available disk space - proceeding"u8.ToArray(),
                cancellationToken: cancellationToken
            );

            return null;
        }

        if (IsEnough(available))
        {
            return null;
        }

        return await this.LowAsync(values: values, settings: settings, cancellationToken: cancellationToken);
    }

    // [ "${available_kb}" -ge "${MIN_DISK_SPACE_KB}" ] for a value of ASCII digits: a number too great for bash's
    // intmax_t is "integer expected" there (status 2), which main took as too little space; the tool does not print
    // bash's message for it (a file system of 8 EiB or more)
    public static bool IsEnough(ReadOnlySpan<byte> available)
    {
        return long.TryParse(
                utf8Text: available,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out long kibibytes
            )
            && kibibytes >= MinimumKibibytes;
    }

    // $(( ${available_kb:-0} / 1024 / 1024 )), wrapping as bash's arithmetic does
    public static long Gibibytes(ReadOnlySpan<byte> available)
    {
        return BashArithmetic.TryValue(value: available, out long kibibytes) ? kibibytes / 1024 / 1024 : 0;
    }

    private async ValueTask<int> LowAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (!settings.WebhookUrl.IsEmpty)
        {
            byte[]? again = await this.AvailableAsync(values: values, cancellationToken: cancellationToken);

            if (again is null)
            {
                return DIED;
            }

            string title = "Low Disk Space" + (values.Owner.Length == 0 ? string.Empty : " [" + values.Owner + "]");
            NoticeDecision decision = await this._notice.SendAsync(
                request: new(
                    Values: values,
                    Settings: settings,
                    StateFile: DedupNotice.StateFile(values: values, key: NOTICE_KEY, owner: values.Owner),
                    Kind: LOW_DISK_SPACE,
                    Name: "low disk space",
                    Options:
                    [
                        "--title"u8.ToArray(),
                        Encoding.UTF8.GetBytes(title),
                        "--available"u8.ToArray(),
                        Number(Gibibytes(again)),
                        "--minimum"u8.ToArray(),
                        Number(MinimumKibibytes / 1024 / 1024),
                    ]
                ),
                cancellationToken: cancellationToken
            );

            if (decision == NoticeDecision.Ended)
            {
                return DIED;
            }
        }

        await this._log.WarnAsync(
            message: "Insufficient disk space - skipping all work this cycle"u8.ToArray(),
            cancellationToken: cancellationToken
        );

        return SKIPPED;
    }

    // disk_space_available_kb: the digits config disk-space printed (empty for none), or null when it died
    private async ValueTask<byte[]?> AvailableAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        ToolAnswer answer = await this._tools.ConfigAsync(
            arguments: ["config", "disk-space", "--work", values.Work, "--home", values.Home ?? string.Empty],
            cancellationToken: cancellationToken
        );

        if (answer.Status != 0)
        {
            await this.DieAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add("Could not read the available disk space: "u8)
                    .Add(values.Command.Span)
                    .Add(" config disk-space gave no answer"u8)
                    .ToArray()
            );

            return null;
        }

        byte[] text = CommandSubstitution.Text(answer.Output.Span);

        if (text.AsSpan().IndexOfAnyExceptInRange(lowInclusive: (byte)'0', highInclusive: (byte)'9') >= 0)
        {
            await this.DieAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add("Could not read the available disk space: "u8)
                    .Add(values.Command.Span)
                    .Add(" config disk-space printed a line oneshot does not apply"u8)
                    .ToArray()
            );

            return null;
        }

        return text;
    }

    private ValueTask DieAsync(byte[] message, CancellationToken cancellationToken)
    {
        return this._log.DieAsync(message: message, cancellationToken: cancellationToken);
    }

    private static byte[] Number(long value)
    {
        return Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture));
    }
}
