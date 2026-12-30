using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// main's run_daily_digest_rollover, run by the tool right after the run lock (slice 114 of ~122 of #252), with lib/state's
// and lib/discord's messages: for the owner (with none, for each directory "${ORCHESTRATOR_STATE_DIR}"/*/ gives, in
// glob order, that holds a session-denials.* entry) send_daily_digest_if_due takes the owner's digest lock on the
// descriptor bash's exec {lock_fd}> would take, then works out the days due (state digest-due), sends each day's digest
// (state session-denials-summary of the day and the day before, discord payload daily-digest, posted as _discord_post's curl
// posted it) and moves the marker (state save-digest-marker), and prunes the old session-denials files (state
// prune-session-denials). The state and discord commands are answered in this process, as the tool bash ran answered
// them; date's days are GnuDate's. Nothing here stops the run.
public sealed class DigestRollover
{
    private const string PERMISSIONS_WEBHOOK = "DISCORD_WEBHOOK_URL_PERMISSIONS";

    private const string CATCH_UP = "\ncatch-up ";

    private const int WOULD_BLOCK = 11;

    private readonly RunLock _lock;
    private readonly IBashLog _log;
    private readonly WebhookPoster _poster;
    private readonly IStartUpTools _tools;

    public DigestRollover(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
        this._lock = new(tools: tools, log: log);
        this._poster = new(tools: tools, log: log);
    }

    public async ValueTask RunAsync(StartUpValues values, EnvSettings settings, CancellationToken cancellationToken)
    {
        if (values.Owner.Length != 0)
        {
            await this.IfDueAsync(
                owner: values.Owner,
                values: values,
                settings: settings,
                cancellationToken: cancellationToken
            );

            return;
        }

        foreach (string owner in this.RecordingOwners(values.StateDirectory))
        {
            await this.IfDueAsync(
                owner: owner,
                values: values,
                settings: settings,
                cancellationToken: cancellationToken
            );
        }
    }

    // The names "${ORCHESTRATOR_STATE_DIR}"/*/ gives (not hidden, a directory or a link to one), sorted as bash's glob
    // sorts them (strcoll in LC_COLLATE), each kept when compgen -G finds a session-denials.* entry in it. The tool has
    // en_US's weights only for digits and the hyphen, so RunLock.Refusal leaves more than one owner in English to
    // bash; should one more appear after that, they are sorted by their bytes rather than stop the run.
    private List<string> RecordingOwners(string stateDirectory)
    {
        bool english = this.IsEnglishCollation();
        List<string> names = Recording(tools: this._tools, stateDirectory: stateDirectory);

        try
        {
            names.Sort(
                (left, right) =>
                    StateCollation.Compare(
                        left: Encoding.UTF8.GetBytes(left),
                        right: Encoding.UTF8.GetBytes(right),
                        english: english
                    )
            );
        }
        catch (InvalidOperationException exception) when (exception.InnerException is StateRefusedException)
        {
            names.Sort(StringComparer.Ordinal);
        }

        return names;
    }

    // The owners "${ORCHESTRATOR_STATE_DIR}"/*/ gives that have a session-denials.* entry, unsorted
    internal static List<string> Recording(IStartUpTools tools, string stateDirectory)
    {
        return
        [
            .. (tools.Entries(stateDirectory) ?? []).Where(name =>
                !name.StartsWith('.', StringComparison.Ordinal)
                && !name.Contains('\ufffd', StringComparison.Ordinal)
                && tools.IsDirectory(stateDirectory + "/" + name)
                && (tools.Entries(stateDirectory + "/" + name) ?? []).Any(static entry =>
                    entry.StartsWith("session-denials.", StringComparison.Ordinal)
                )
            ),
        ];
    }

    // send_daily_digest_if_due
    private async ValueTask IfDueAsync(
        string owner,
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        string directory = values.StateDirectory + "/" + owner;
        string lockFile = directory + "/.digest.lock";
        int descriptor = -1;

        if (this._tools.MakeDirectoryParentsFailure(Encoding.UTF8.GetBytes(directory)) is null)
        {
            descriptor = this.OpenDigestLock(lockFile);
        }

        if (descriptor < 0)
        {
            await this.WarnAsync(
                "Daily digest for "
                    + owner
                    + ": could not open the digest lock "
                    + lockFile
                    + ", skipping the digest this tick",
                cancellationToken
            );

            return;
        }

        try
        {
            int error = this._tools.LockExclusive(descriptor);

            if (error == 0)
            {
                await new DigestSender(
                    tools: this._tools,
                    log: this._log,
                    poster: this._poster,
                    rollover: this
                ).RunAsync(owner: owner, values: values, settings: settings, cancellationToken: cancellationToken);

                return;
            }

            if (error != WOULD_BLOCK)
            {
                await this._log.ErrorTextAsync(
                    text: GnuMessages.Lock(descriptor: descriptor, error: error),
                    cancellationToken: cancellationToken
                );
            }

            await this.InfoAsync(
                "Daily digest for " + owner + ": another run holds the digest lock, leaving the digest to it",
                cancellationToken
            );
        }
        finally
        {
            this._tools.CloseDescriptor(descriptor);
        }
    }

    // exec {lock_fd}>: where bash would put it; should the runtime have opened that descriptor since the check, the
    // lowest free from 10 rather than over the runtime's
    private int OpenDigestLock(string lockFile)
    {
        int? target = this._lock.DigestDescriptor();

        return this._tools.OpenForWriting(
            path: Encoding.UTF8.GetBytes(lockFile),
            at: target is { } free && this._tools.Descriptor(free) == DescriptorUse.CLOSED ? free : null,
            error: out _
        );
    }

    internal bool IsUtf8()
    {
        return this._lock.IsUtf8();
    }

    internal bool IsEnglishCollation()
    {
        return StateTextLocales.IsEnglishCollation(this._lock.Locale("LC_COLLATE")) ?? false;
    }

    internal string Locale(string category)
    {
        return this._lock.Locale(category);
    }

    internal ValueTask WarnAsync(string message, CancellationToken cancellationToken)
    {
        return this._log.WarnAsync(message: Encoding.UTF8.GetBytes(message), cancellationToken: cancellationToken);
    }

    internal ValueTask InfoAsync(string message, CancellationToken cancellationToken)
    {
        return this._log.InfoAsync(message: Encoding.UTF8.GetBytes(message), cancellationToken: cancellationToken);
    }

    // The webhook _discord_webhook_for permissions resolves: DISCORD_WEBHOOK_URL_PERMISSIONS, else DISCORD_WEBHOOK_URL
    internal static ReadOnlyMemory<byte> Webhook(EnvSettings settings)
    {
        ReadOnlyMemory<byte> permissions = settings.Setting(PERMISSIONS_WEBHOOK);

        return permissions.IsEmpty ? settings.WebhookUrl : permissions;
    }

    internal static string Status(int status)
    {
        return status.ToString(CultureInfo.InvariantCulture);
    }

    internal static string CatchUp => CATCH_UP;
}
