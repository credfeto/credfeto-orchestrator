using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// The lib/state (and lib/workflow-board) writes whose bash is gone: each takes the steps of the shell commands it
// replaces (ShellSteps), on paths joined as bash joins them, so it leaves the files as bash would have for any input.
// A step that fails as its command would have fails the write (StateStepFailedException, exit 1) where the function
// took the failure as one; the steps the function ignored the failure of are taken all the same.
[SupportedOSPlatform("linux")]
public static class StateShellWrites
{
    private const string SESSION_DENIALS = "session-denials.";
    private const string MARKER = "last-digest-sent";
    private const string LOCALE_ALL = "LC_ALL";
    private const string LOCALE_CTYPE = "LC_CTYPE";
    private const string LOCALE_COLLATE = "LC_COLLATE";

    // The categories Locale reads
    internal const string LocaleCtype = LOCALE_CTYPE;
    internal const string LocaleCollate = LOCALE_COLLATE;
    private const string LANGUAGE = "LANG";
    private const string TIME_ZONE = "TZ";
    private const string TIME_ZONE_DIRECTORY = "TZDIR";
    private const byte NEWLINE = (byte)'\n';
    private const byte FIRST_NON_ASCII = 0x80;

    // input is only read by save-project-cache; environment gives the caller's TZ, TZDIR and locale variables, which
    // only the prune reads
    public static async ValueTask RunAsync(
        StateCommand command,
        Stream input,
        Func<string, string?> environment,
        CancellationToken cancellationToken
    )
    {
        switch (command.Query)
        {
            case StateQuery.SAVE_PROJECT_CACHE:
                await ProjectCacheAsync(command: command, input: input, cancellationToken: cancellationToken);

                break;
            case StateQuery.PRUNE_SESSION_DENIALS:
                Prune(command: command, environment: environment);

                break;
            case StateQuery.SAVE_DIGEST_MARKER:
                DigestMarker(command);

                break;
            default:
                Counter(command);

                break;
        }
    }

    // The counters, the rate-limit reset, the markers and the removals
    private static void Counter(StateCommand command)
    {
        switch (command.Query)
        {
            case StateQuery.SAVE_INFRA_FAILURES:
                // save_infra_failure_count: mkdir -p, then printf '%s\n' of the count > the file
                Save(
                    directory: Session(command),
                    path: ItemFile(command: command, type: Type(command), suffix: "infra-failures"),
                    content: command.Option(StateCommandParser.Count)
                );

                break;
            case StateQuery.SAVE_INVOCATIONS:
                // save_pr_invocation_counts / save_issue_invocation_counts: printf '%s %s\n' of the total and idle
                Save(
                    directory: Session(command),
                    path: ItemFile(command: command, type: Type(command), suffix: "invocations"),
                    content: command.Option(StateCommandParser.Total) + " " + command.Option(StateCommandParser.Idle)
                );

                break;
            case StateQuery.SAVE_ENV_UNBLOCK_ATTEMPTS:
                // save_env_unblock_attempts: the file is always the PR's
                Save(
                    directory: Session(command),
                    path: ItemFile(command: command, type: StateCommandParser.PullRequest, suffix: "env-unblocks"),
                    content: command.Option(StateCommandParser.Total)
                );

                break;
            case StateQuery.SAVE_RATE_LIMIT:
                RateLimit(command);

                break;
            case StateQuery.CLEAR_RATE_LIMIT:
                // clear_owner_rate_limit: rm -f of the file
                Step(ShellSteps.RemoveForced(Bytes(RateLimitFile(command))));

                break;
            case StateQuery.MARK:
                // The mark_* functions: mkdir -p (its failure ignored), then touch of the marker
                _ = ShellSteps.MakeDirectoryParents(Bytes(Session(command)));
                Step(ShellSteps.Touch(Substituted(KindFile(command))));

                break;
            default:
                // The clear_* functions: rm -f of the file
                Step(ShellSteps.RemoveForced(Substituted(KindFile(command))));

                break;
        }
    }

    // mkdir -p of the directory, which must succeed, then printf '%s\n' of content > path
    private static void Save(string directory, string path, string content)
    {
        Step(ShellSteps.MakeDirectoryParents(Bytes(directory)));
        Step(ShellSteps.Redirect(path: Bytes(path), content: Bytes(content + "\n")));
    }

    // save_rate_limit: mkdir -p "$(dirname "$file")", whose output loses its trailing newlines, then the write
    private static void RateLimit(StateCommand command)
    {
        byte[] file = Bytes(RateLimitFile(command));
        Step(ShellSteps.MakeDirectoryParents(Substituted(ShellSteps.DirectoryName(file))));
        Step(ShellSteps.Redirect(path: file, content: Bytes(command.Option(StateCommandParser.Reset) + "\n")));
    }

    // owner_rate_limit_file
    private static string RateLimitFile(StateCommand command)
    {
        return StatePaths.RateLimit(
            stateDirectory: command.Option(StateCommandParser.StateDirectory),
            owner: command.Option(StateCommandParser.Owner)
        );
    }

    // save_daily_digest_marker: mkdir -p of the marker's directory (failure ignored), then printf '%s\n' of the day >
    // marker.tmp and, when that worked, mv marker.tmp marker
    private static void DigestMarker(StateCommand command)
    {
        string directory =
            command.Option(StateCommandParser.StateDirectory) + "/" + command.Option(StateCommandParser.Owner);
        byte[] marker = Bytes(directory + "/" + MARKER);
        byte[] temporary = [.. marker, .. ".tmp"u8];

        _ = ShellSteps.MakeDirectoryParents(Bytes(directory));
        Step(ShellSteps.Redirect(path: temporary, content: Bytes(command.Option(StateCommandParser.Day) + "\n")));
        Step(ShellSteps.Move(source: temporary, destination: marker));
    }

    // save_project_cache: the content worked out first (a malformed stdin refused before anything changes), then
    // mkdir -p of the session directory, which must succeed, and jq's output > project-cache.json
    private static async ValueTask ProjectCacheAsync(
        StateCommand command,
        Stream input,
        CancellationToken cancellationToken
    )
    {
        await using MemoryStream lines = new();
        await input.CopyToAsync(destination: lines, cancellationToken: cancellationToken);
        string session = command.Option(StateCommandParser.SessionDirectory);
        byte[] content = ProjectCache.Content(
            repository: command.Option(StateCommandParser.Repository),
            projectId: command.Option(StateCommandParser.ProjectId),
            statusFieldId: command.Option(StateCommandParser.StatusFieldId),
            options: ProjectCache.DecodeOptions(lines.GetBuffer().AsSpan(start: 0, length: (int)lines.Length)),
            cacheVersion: command.Option(StateCommandParser.CacheVersion),
            cachedAt: command.Option(StateCommandParser.CachedAt)
        );

        Step(ShellSteps.MakeDirectoryParents(Bytes(session)));
        Step(ShellSteps.Redirect(path: Bytes(ProjectCache.FilePath(session)), content: content));
    }

    // prune_session_denials_files: the cutoff from date (its failure removes nothing), then, in the glob's order,
    // rm -f of each session-denials.<day> that [ -f ] takes, whose day has the date's shape and sorts before the
    // cutoff, going on after a failed removal
    private static void Prune(StateCommand command, Func<string, string?> environment)
    {
        string today = command.Option(StateCommandParser.Today);
        string retention = command.Option(StateCommandParser.RetentionDays);
        string cutoff = StateCalendar.DaysBefore(
            day: today,
            days: retention,
            timeZone: environment(TIME_ZONE),
            directory: environment(TIME_ZONE_DIRECTORY)
        )
            ?? throw new StateStepFailedException(
                $"date -d '{today} -{retention} day' failed, so no session-denials file is removed"
            );

        byte[] directory = Bytes(
            command.Option(StateCommandParser.StateDirectory) + "/" + command.Option(StateCommandParser.Owner)
        );
        IReadOnlyList<byte[]> old = OldFiles(
            directory: directory,
            cutoff: Encoding.ASCII.GetBytes(cutoff),
            ctype: Locale(environment: environment, category: LOCALE_CTYPE),
            collate: Locale(environment: environment, category: LOCALE_COLLATE)
        );
        List<string> failures = [];

        foreach (byte[] file in old.Where(IsRegularFile))
        {
            if (ShellSteps.RemoveForced(file) is { } failure)
            {
                failures.Add(failure);
            }
        }

        if (failures.Count > 0)
        {
            throw new StateStepFailedException(string.Join(separator: '\n', values: failures));
        }
    }

    // The files the loop removes when [ -f ] takes them, in the glob's order (LC_COLLATE's): the names the glob finds
    // whose day the date regex takes and [[ < ]] puts before the cutoff in the caller's locale. With a locale the tool
    // does not know, a day that is not ASCII is refused, as is one the known locales decide differently.
    private static IReadOnlyList<byte[]> OldFiles(
        ReadOnlySpan<byte> directory,
        byte[] cutoff,
        string ctype,
        string collate
    )
    {
        byte[] prefix = Encoding.ASCII.GetBytes(SESSION_DENIALS);
        byte[] path = [.. directory, (byte)'/'];
        IReadOnlyList<byte[]> days =
        [
            .. (UnixFiles.DirectoryNames(directory) ?? [])
                .Where(name => name.AsSpan().StartsWith(prefix))
                .Select(name => name[prefix.Length..]),
        ];
        DigestLocale? known = DigestLocale.From(ctype: ctype, collate: collate);
        DigestLocale locale = known ?? Agreed(days: days, cutoff: cutoff);

        return
        [
            .. days.Where(day => IsOld(day: day, cutoff: cutoff, locale: locale))
                .Order(new CollationOrder(locale.English))
                .Select(day => (byte[])[.. path, .. prefix, .. day]),
        ];
    }

    // [[ "${day}" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}$ ]] && [[ "${day}" < "${cutoff}" ]]
    private static bool IsOld(byte[] day, byte[] cutoff, DigestLocale locale)
    {
        return StateDigest.IsDateShaped(text: day, locale: locale.Regex)
            && StateCollation.Compare(left: day, right: cutoff, english: locale.English) < 0;
    }

    // A locale the tool does not know: only ASCII days, decided alike in every locale it knows
    private static DigestLocale Agreed(IReadOnlyList<byte[]> days, byte[] cutoff)
    {
        if (
            days.Any(day =>
                day.AsSpan().ContainsAnyInRange(lowInclusive: FIRST_NON_ASCII, highInclusive: byte.MaxValue)
            )
        )
        {
            throw new StateRefusedException(
                "a session-denials file's day is not ASCII, which bash reads by a locale the tool does not know"
            );
        }

        DigestLocale first = DigestLocale.All[0];

        if (
            days.Any(day =>
                DigestLocale.All.Any(each =>
                    IsOld(day: day, cutoff: cutoff, locale: each) != IsOld(day: day, cutoff: cutoff, locale: first)
                )
            )
        )
        {
            throw new StateRefusedException(
                "a session-denials file's day is old in some locales and not in others, and the tool does not know "
                    + "the caller's"
            );
        }

        return first;
    }

    // [ -f file ]: stat, following links
    private static bool IsRegularFile(byte[] file)
    {
        return UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: file, follow: true, error: out _)
            is { IsRegularFile: true };
    }

    // The locale a category takes from the environment, as setlocale reads it: LC_ALL, else the category's own, else
    // LANG, an empty one counting as unset; nothing at all is C
    internal static string Locale(Func<string, string?> environment, string category)
    {
        return new[] { LOCALE_ALL, category, LANGUAGE }
            .Select(environment)
            .FirstOrDefault(value => !string.IsNullOrEmpty(value))
            ?? string.Empty;
    }

    // <SESSION_BASE_DIR>/<type>_<id>.<suffix>
    private static string ItemFile(StateCommand command, string type, string suffix)
    {
        return StatePaths.ItemFile(
            sessionDirectory: command.Option(StateCommandParser.SessionDirectory),
            itemType: type,
            itemId: command.Option(StateCommandParser.ItemId),
            suffix: suffix
        );
    }

    private static string Session(StateCommand command)
    {
        return command.Option(StateCommandParser.SessionDirectory);
    }

    private static string Type(StateCommand command)
    {
        return command.Option(StateCommandParser.ItemType);
    }

    // A marker or state file: <SESSION_BASE_DIR>/<type>_<id>.<kind>
    private static string KindFile(StateCommand command)
    {
        return ItemFile(command: command, type: Type(command), suffix: command.Option(StateCommandParser.Kind));
    }

    // A path the function prints and bash takes through $(...), which drops its trailing newlines
    private static byte[] Substituted(string path)
    {
        return Substituted(Bytes(path));
    }

    private static byte[] Substituted(ReadOnlySpan<byte> path)
    {
        return path.TrimEnd(NEWLINE).ToArray();
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    private static void Step(string? failure)
    {
        if (failure is not null)
        {
            throw new StateStepFailedException(failure);
        }
    }

    // strcoll in LC_COLLATE, which sorts the glob's names
    private sealed class CollationOrder : IComparer<byte[]>
    {
        private readonly bool _english;

        public CollationOrder(bool english)
        {
            this._english = english;
        }

        public int Compare(byte[]? x, byte[]? y)
        {
            return StateCollation.Compare(left: x ?? [], right: y ?? [], english: this._english);
        }
    }
}
