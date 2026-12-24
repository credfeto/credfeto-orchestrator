using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// main's run lock, taken by the tool after the start-up checks (slice 114 of ~122 of #252), with its messages: mkdir -p
// of the state directory's locks directory (mkdir's own line, then die's, when it fails), `exec 9>` of the owner's
// lock file (_global.lock with no owner) and flock --exclusive --nonblock 9. A lock another run holds, or a flock that
// fails (its own line first), prints main's info line and ends the run with status 0, as main's exit 0 did. Descriptor
// 9 has no close-on-exec, so the oneshot run exec runs holds the lock for the rest of the tick and every command after
// it has the descriptor, as bash's had. A lock file that cannot be opened (a directory, say) leaves the lock and the
// digest to bash (LeftToBash), so bash's own line for the redirection is bash's.
public sealed class RunLock
{
    public const int LockDescriptor = 9;

    // Where bash's exec {var}> puts a descriptor: the lowest free from 10 (fcntl F_DUPFD)
    public const int FirstVariableDescriptor = 10;

    // A descriptor search that runs past this finds nothing bash could use
    private const int LAST_DESCRIPTOR = 1 << 20;

    // The lock file could not be opened: the lock and the digest are left to bash, whose mkdir -p then finds the
    // directory made here and whose exec 9> fails with its own line, as it would have
    public const int LeftToBash = -1;

    private const int WOULD_BLOCK = 11;

    private const int HELD = 0;

    private const int DIED = 1;

    private static readonly char[] GlobCharacters = ['*', '?', '[', '\\'];

    private readonly IBashLog _log;
    private readonly IStartUpTools _tools;

    public RunLock(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
    }

    // The descriptor bash's exec {lock_fd}> would take for the digest lock, inside send_daily_digest_if_due's
    // `{ ...; } 2>/dev/null`: bash first saves descriptor 2 at the lowest descriptor from 10 it does not have open (none
    // when 2 is closed: the redirection is undone by closing it), so the lock takes the next one it does not have open
    // (one the runtime has open with close-on-exec is free to bash); null when there is none
    public int? DigestDescriptor()
    {
        int skip = this._tools.Descriptor(2) == DescriptorUse.CLOSED ? 0 : 1;

        for (int descriptor = FirstVariableDescriptor; descriptor < LAST_DESCRIPTOR; ++descriptor)
        {
            if (this._tools.Descriptor(descriptor) == DescriptorUse.INHERITED)
            {
                continue;
            }

            if (skip == 0)
            {
                return descriptor;
            }

            --skip;
        }

        return null;
    }

    // Why the tool cannot take the lock and run the daily digest exactly as bash would, or null: a descriptor bash
    // would use (9, or the digest lock's) is one of the runtime's own; the state directory holds text GNU mkdir would
    // quote differently, starts with a dash or (with no owner) holds what bash's glob would read as a pattern; the
    // locale is not one the tool knows; LANGUAGE could translate mkdir's, date's or flock's messages; TZ or TZDIR is not
    // UTF-8; or, with no owner, the state directory has a directory whose name bash's glob would read as a pattern or
    // that is not UTF-8, or more than one owner to send the digest for in an English collation, whose order of letters
    // the tool does not have. run check refuses then, and run exec leaves both steps to bash.
    public string? Refusal(StartUpValues values)
    {
        if (this._tools.Descriptor(LockDescriptor) == DescriptorUse.RUNTIME)
        {
            return "descriptor 9 is one of the runtime's";
        }

        int? digest = this.DigestDescriptor();

        if (digest is null || this._tools.Descriptor(digest.Value) == DescriptorUse.RUNTIME)
        {
            return "the descriptor bash would take for the digest lock is one of the runtime's";
        }

        return StateDirectoryRefusal(values.StateDirectory)
            ?? this.EnvironmentRefusal()
            ?? (values.Owner.Length == 0 ? this.OwnerDirectoriesRefusal(values.StateDirectory) : null);
    }

    // null to carry on, the lock held on descriptor 9; LeftToBash; else the status the run ends with, having said why
    public async ValueTask<int?> RunAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        string lockDirectory = values.StateDirectory + "/locks";
        MakeDirectoryFailure? notMade = this._tools.MakeDirectoryParentsFailure(Encoding.UTF8.GetBytes(lockDirectory));

        if (notMade is not null)
        {
            await this._log.ErrorTextAsync(
                text: GnuMessages.MakeDirectory(failure: notMade, utf8: this.IsUtf8()),
                cancellationToken: cancellationToken
            );
            await this._log.DieAsync(
                message: Encoding.UTF8.GetBytes("Failed to create lock directory at " + lockDirectory),
                cancellationToken: cancellationToken
            );

            return DIED;
        }

        string owner = values.Owner.Length == 0 ? "_global" : values.Owner;
        int opened = this._tools.OpenForWriting(
            path: Encoding.UTF8.GetBytes(lockDirectory + "/" + owner + ".lock"),
            at: LockDescriptor,
            error: out _
        );

        if (opened < 0)
        {
            return LeftToBash;
        }

        int error = this._tools.LockExclusive(LockDescriptor);

        if (error == 0)
        {
            return null;
        }

        if (error != WOULD_BLOCK)
        {
            await this._log.ErrorTextAsync(
                text: GnuMessages.Lock(descriptor: LockDescriptor, error: error),
                cancellationToken: cancellationToken
            );
        }

        await this._log.InfoAsync(
            cancellationToken: cancellationToken,
            message: Encoding.UTF8.GetBytes(
                "Another oneshot instance is already running for '"
                    + (values.Owner.Length == 0 ? "global" : values.Owner)
                    + "' - exiting cleanly"
            )
        );

        return HELD;
    }

    // Whether LC_CTYPE, as the programs bash ran take it (LC_ALL, else LC_CTYPE, else LANG), is UTF-8
    internal bool IsUtf8()
    {
        return StateTextLocales.IsUtf8(this.Locale("LC_CTYPE")) ?? false;
    }

    // ${LC_ALL:-${<category>:-${LANG:-}}}
    internal string Locale(string category)
    {
        return First(this._tools.Variable("LC_ALL"), this._tools.Variable(category), this._tools.Variable("LANG"));
    }

    private static string First(params string?[] values)
    {
        return values.FirstOrDefault(static value => !string.IsNullOrEmpty(value)) ?? string.Empty;
    }

    // Printable ASCII but a backslash or an apostrophe (which quote() escapes in some locales), not starting with a dash
    // (which mkdir would take as an option)
    private static string? StateDirectoryRefusal(string directory)
    {
        bool plain = directory.All(static c => c is >= ' ' and <= '~' and not '\\' and not '\'');

        return plain && !directory.StartsWith('-', StringComparison.Ordinal)
            ? null
            : "the state directory holds text mkdir's message would show otherwise";
    }

    private string? EnvironmentRefusal()
    {
        if (DigestLocale.From(ctype: this.Locale("LC_CTYPE"), collate: this.Locale("LC_COLLATE")) is null)
        {
            return "the locale is not one the tool knows";
        }

        if (!string.IsNullOrEmpty(this._tools.Variable("LANGUAGE")))
        {
            return "LANGUAGE is set";
        }

        bool replaced = new[] { this._tools.Variable("TZ"), this._tools.Variable("TZDIR") }.Any(static value =>
            value is not null && value.Contains('�', StringComparison.Ordinal)
        );

        return replaced ? "TZ or TZDIR is not UTF-8" : null;
    }

    // With no owner the digest goes through "${ORCHESTRATOR_STATE_DIR}"/*/ and asks compgen -G of each: the state
    // directory and each directory name the glob gives must hold no pattern character, and be UTF-8
    private string? OwnerDirectoriesRefusal(string stateDirectory)
    {
        if (stateDirectory.IndexOfAny(GlobCharacters) >= 0)
        {
            return "the state directory holds a pattern character";
        }

        bool unusable = (this._tools.Entries(stateDirectory) ?? []).Any(name =>
            !name.StartsWith('.', StringComparison.Ordinal)
            && (name.IndexOfAny(GlobCharacters) >= 0 || name.Contains('�', StringComparison.Ordinal))
            && this._tools.IsDirectory(stateDirectory + "/" + name)
        );

        if (unusable)
        {
            return "a directory in the state directory has a name that is not UTF-8 or holds a pattern character";
        }

        // The glob sorts the owners in LC_COLLATE, whose English weights the tool has only for digits and the hyphen
        bool english = StateTextLocales.IsEnglishCollation(this.Locale("LC_COLLATE")) ?? false;

        return english && DigestRollover.Recording(tools: this._tools, stateDirectory: stateDirectory).Count > 1
            ? "with no owner, more than one owner's digest would go in an English collation order"
            : null;
    }

    internal static string Number(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
