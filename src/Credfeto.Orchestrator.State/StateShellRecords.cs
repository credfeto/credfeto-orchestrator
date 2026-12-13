using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// The lib/state record writes whose bash is gone (save-precheck-result, save-last-diagnostic, record-pull-duration,
// record-preflight-failure, append-session-denials): each takes the steps of the shell commands it replaces
// (ShellSteps), on the paths the function built (joined as bash joins them, its $(...) dropping their trailing
// newlines), and works out what it writes from the files as the function's grep, tail, read -r, [[ =~ ]] and $(( ))
// do in the caller's locale. A step that fails as its command would have fails the write (StateStepFailedException,
// exit 1) where the function took the failure as one; the steps the function ignored the failure of are taken all
// the same.
[SupportedOSPlatform("linux")]
public static class StateShellRecords
{
    private const byte NEWLINE = (byte)'\n';

    // The longest history size taken: 18 digits, which a 64-bit count always holds
    private const int LONGEST_COUNT = 18;

    // read -r recorded_image recorded_head recorded_failures
    private const int RECORD_FIELDS = 3;

    // input is only read by save-last-diagnostic, and environment's locale variables by record-pull-duration (none
    // matter to it but the warnings) and record-preflight-failure. The result is what the function printed (only
    // record-preflight-failure prints anything) and, as its warning, the lines grep wrote to stderr.
    public static async ValueTask<StateResult> RunAsync(
        StateCommand command,
        Stream input,
        Func<string, string?> environment,
        CancellationToken cancellationToken
    )
    {
        switch (command.Query)
        {
            case StateQuery.SAVE_PRECHECK_RESULT:
                PrecheckResult(command);

                return Done();
            case StateQuery.SAVE_LAST_DIAGNOSTIC:
                await LastDiagnosticAsync(command: command, input: input, cancellationToken: cancellationToken);

                return Done();
            case StateQuery.RECORD_PULL_DURATION:
                return PullDuration(command);
            case StateQuery.RECORD_PREFLIGHT_FAILURE:
                return PreflightFailure(command: command, environment: environment);
            default:
                SessionDenials(command);

                return Done();
        }
    }

    private static StateResult Done()
    {
        return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: StateQueries.Answered);
    }

    // save_precheck_result: mkdir -p of the session directory (its failure ignored), then printf '%s\n%s\n' of the sha
    // and the status > <file>.tmp and mv -f of that over the file; when either fails, rm -f of <file>.tmp (its failure
    // ignored), and the write failed
    private static void PrecheckResult(StateCommand command)
    {
        string session = command.Option(StateCommandParser.SessionDirectory);
        byte[] file = Substituted(
            StatePaths.Precheck(sessionDirectory: session, key: command.Option(StateCommandParser.Key))
        );
        byte[] temporary = [.. file, .. ".tmp"u8];
        string content =
            command.Option(StateCommandParser.Sha) + "\n" + command.Option(StateCommandParser.Status) + "\n";

        _ = ShellSteps.MakeDirectoryParents(Bytes(session));
        string? failure = ShellSteps.Redirect(path: temporary, content: Bytes(content))
            ?? ShellSteps.Move(source: temporary, destination: file);

        if (failure is not null)
        {
            _ = ShellSteps.RemoveForced(temporary);

            throw new StateStepFailedException(failure);
        }
    }

    // save_last_diagnostic: the text is stdin less the newline the here-string ended it with (refused, with nothing
    // done, when it does not end with one); mkdir -p of the session directory (its failure ignored), then printf '%s'
    // of the text > <type>_<id>.last-diagnostic
    private static async ValueTask LastDiagnosticAsync(
        StateCommand command,
        Stream input,
        CancellationToken cancellationToken
    )
    {
        await using MemoryStream text = new();
        await input.CopyToAsync(destination: text, cancellationToken: cancellationToken);

        if (text.Length == 0 || text.GetBuffer()[text.Length - 1] != NEWLINE)
        {
            throw new StateRefusedException("the text on stdin does not end with the newline a here-string adds");
        }

        string session = command.Option(StateCommandParser.SessionDirectory);
        byte[] file = Substituted(ItemFile(command: command, suffix: "last-diagnostic"));

        _ = ShellSteps.MakeDirectoryParents(Bytes(session));
        Step(ShellSteps.Redirect(path: file, content: text.GetBuffer().AsSpan(start: 0, length: (int)text.Length - 1)));
    }

    // record_pull_duration: mkdir -p of the history's directory (dirname, its trailing newlines dropped by $(...)),
    // which must succeed; the lines grep -E '^[0-9]+$' prints of the history when [ -f ] takes it (its complaints on
    // stderr), as $(...) keeps them; then printf '%s\n' of those and of the duration, through the same grep and
    // tail -n <history size>, > <file>.tmp, and mv of that over the file (into it, when it is a directory), each of
    // which must succeed; <file>.tmp stays when the mv fails
    private static StateResult PullDuration(StateCommand command)
    {
        long keep = HistorySize(command.Option(StateCommandParser.HistorySize));
        byte[] file = Substituted(
            StatePaths.PullDurations(
                stateDirectory: command.Option(StateCommandParser.StateDirectory),
                owner: command.Option(StateCommandParser.Owner)
            )
        );
        byte[] temporary = [.. file, .. ".tmp"u8];

        Step(ShellSteps.MakeDirectoryParents(Substituted(ShellSteps.DirectoryName(file))));

        List<string> warnings = [];
        List<byte[]> existing = Samples(file: file, warnings: warnings);

        // The two printf of the group: the existing lines as the command substitution kept them (a newline between
        // each, none after the last), a newline, then the duration and a newline
        byte[] lines =
        [
            .. existing.SelectMany((line, index) => index == 0 ? line : [NEWLINE, .. line]),
            NEWLINE,
            .. Bytes(command.Option(StateCommandParser.Duration)),
            NEWLINE,
        ];
        List<byte[]> kept = StateGrep.DigitLines(content: lines, failed: false, hole: false);
        byte[] content = Joined(kept.Skip((int)Math.Max(val1: 0, val2: kept.Count - keep)));

        string? failure = ShellSteps.Redirect(path: temporary, content: content)
            ?? ShellSteps.Move(source: temporary, destination: file);

        if (failure is not null)
        {
            warnings.Add(failure);

            throw new StateStepFailedException(string.Join(separator: '\n', values: warnings));
        }

        return new(
            Output: ReadOnlyMemory<byte>.Empty,
            ExitCode: StateQueries.Answered,
            Warning: warnings.Count == 0 ? null : string.Join(separator: '\n', values: warnings)
        );
    }

    // tail -n's count as the lib passes it, PULL_DURATION_HISTORY_SIZE (a lib/globals constant, 10): a positive
    // decimal number of up to LONGEST_COUNT digits with no leading zero, anything else refused
    private static long HistorySize(string text)
    {
        if (text.Length is 0 or > LONGEST_COUNT || text[0] == '0' || !StateText.IsDigits(text.AsSpan()))
        {
            throw new StateRefusedException(
                "--history-size is not a positive number shaped as the lib's PULL_DURATION_HISTORY_SIZE (10): " + text
            );
        }

        return long.Parse(s: text, provider: CultureInfo.InvariantCulture);
    }

    // _pull_duration_samples: nothing unless [ -f ] takes the history, else the lines grep -E prints of it, and what
    // grep says on stderr (the file could not be opened or read, or it is binary and a line after that matched) in
    // warnings
    private static List<byte[]> Samples(byte[] file, List<string> warnings)
    {
        string path = Encoding.UTF8.GetString(file);

        if (!StateFile.IsRegularFile(path))
        {
            return [];
        }

        byte[] content = UnixFiles.ReadAsGrep(
            path: path,
            failed: out bool failed,
            hole: out bool hole,
            error: out int error,
            opened: out bool opened
        );

        if (!opened)
        {
            warnings.Add($"grep: {path}: {UnixFiles.Describe(error)}");

            return [];
        }

        if (StateGrep.BinaryMatches(content: content, failed: failed, hole: hole))
        {
            warnings.Add($"grep: {path}: binary file matches");
        }

        if (failed)
        {
            warnings.Add($"grep: {path}: {UnixFiles.Describe(error)}");
        }

        return StateGrep.DigitLines(content: content, failed: failed, hole: hole);
    }

    // record_preflight_failure once it has the image SHA (and the head SHA, - when empty): [ -f ] of the record, then
    // read -r of its first line into recorded image, head and failures (nothing when it cannot be opened); when the
    // image and the head are the same and [[ =~ ^[0-9]+$ ]] takes the failures, $((failures + 1)) (an error in it ends
    // the function, so the write fails with bash's message and nothing done), else 1; then mkdir -p of the session
    // directory and printf '%s %s %s\n' > the record, each of which must succeed; prints "<image> <failures>"
    private static StateResult PreflightFailure(StateCommand command, Func<string, string?> environment)
    {
        string session = command.Option(StateCommandParser.SessionDirectory);

        if (ShellSteps.PrintsHelpOrVersion(Bytes(session)))
        {
            // mkdir would print its help or version into what the function prints; the lib's SESSION_BASE_DIR, the
            // state directory, owner and repository joined by slashes, never reads as an option
            throw new StateRefusedException("--session-dir is an option mkdir -p prints its help or version for");
        }

        string image = command.Option(StateCommandParser.Image);
        string head = command.Option(StateCommandParser.Head);
        byte[] record = Substituted(ItemFile(command: command, suffix: "preflight-failure"));
        long failures = 1;
        string path = Encoding.UTF8.GetString(record);

        if (StateFile.IsRegularFile(path))
        {
            failures = NextFailures(
                content: StateFile.ReadAsCat(path),
                image: Bytes(image),
                head: Bytes(head),
                environment: environment
            );
        }

        string count = failures.ToString(CultureInfo.InvariantCulture);

        Step(ShellSteps.MakeDirectoryParents(Bytes(session)));
        Step(ShellSteps.Redirect(path: record, content: Bytes(image + " " + head + " " + count + "\n")));

        return new(Output: Bytes(image + " " + count), ExitCode: StateQueries.Answered);
    }

    private static long NextFailures(byte[] content, byte[] image, byte[] head, Func<string, string?> environment)
    {
        string ctype = StateShellWrites.Locale(environment: environment, category: StateShellWrites.LocaleCtype);
        string collate = StateShellWrites.Locale(environment: environment, category: StateShellWrites.LocaleCollate);
        IReadOnlyList<byte[]> fields = RecordFields(content: content, utf8: StateTextLocales.IsUtf8(ctype));

        if (!fields[0].AsSpan().SequenceEqual(image) || !fields[1].AsSpan().SequenceEqual(head))
        {
            return 1;
        }

        GitTextLocale? locale = StateTextLocales.From(ctype: ctype, collate: collate);

        if (!StateText.IsDigits(text: fields[2], locale: locale, path: "the recorded failure count"))
        {
            return 1;
        }

        return BashArithmetic.TryIncrement(value: fields[2], result: out long next, error: out string error)
            ? next
            : throw new StateStepFailedException(error);
    }

    // read -r's three fields in the caller's LC_CTYPE; in one the tool does not know, a line holding a byte that is
    // not ASCII is read only when the C and UTF-8 locales read it alike
    private static IReadOnlyList<byte[]> RecordFields(byte[] content, bool? utf8)
    {
        if (utf8 is { } known)
        {
            return StateRead.ReadFirstLineFields(content: content, utf8: known, count: RECORD_FIELDS);
        }

        IReadOnlyList<byte[]> bytes = StateRead.ReadFirstLineFields(
            content: content,
            utf8: false,
            count: RECORD_FIELDS
        );
        IReadOnlyList<byte[]> characters = StateRead.ReadFirstLineFields(
            content: content,
            utf8: true,
            count: RECORD_FIELDS
        );

        return bytes.Zip(characters).All(pair => pair.First.AsSpan().SequenceEqual(pair.Second))
            ? bytes
            : throw new StateRefusedException(
                "the pre-flight record is read differently in C and UTF-8 locales, and the tool does not know the "
                    + "caller's"
            );
    }

    // append_session_denials_line once it has the day and the time: mkdir -p of the file's directory
    // (${state_file%/*}, its failure ignored), then printf of the tab-separated line >> the file
    private static void SessionDenials(StateCommand command)
    {
        byte[] file = Substituted(
            command.Option(StateCommandParser.StateDirectory)
                + "/"
                + command.Option(StateCommandParser.Owner)
                + "/session-denials."
                + command.Option(StateCommandParser.Day)
        );
        string[] fields =
        [
            command.Option(StateCommandParser.Time),
            command.Option(StateCommandParser.Repository),
            command.Option(StateCommandParser.ItemType),
            command.Option(StateCommandParser.ItemId),
            command.Option(StateCommandParser.Denials),
            command.Option(StateCommandParser.Stalled),
            command.Option(StateCommandParser.Quit),
            command.Option(StateCommandParser.Commands),
        ];

        int slash = file.AsSpan().LastIndexOf((byte)'/');
        _ = ShellSteps.MakeDirectoryParents(slash < 0 ? file : file.AsSpan(start: 0, length: slash));
        Step(ShellSteps.Append(path: file, content: Bytes(string.Join(separator: '\t', value: fields) + "\n")));
    }

    // <SESSION_BASE_DIR>/<type>_<id>.<suffix>
    private static string ItemFile(StateCommand command, string suffix)
    {
        return StatePaths.ItemFile(
            sessionDirectory: command.Option(StateCommandParser.SessionDirectory),
            itemType: command.Option(StateCommandParser.ItemType),
            itemId: command.Option(StateCommandParser.ItemId),
            suffix: suffix
        );
    }

    // Each line followed by a newline
    private static byte[] Joined(IEnumerable<byte[]> lines)
    {
        return [.. lines.SelectMany(line => (byte[])[.. line, NEWLINE])];
    }

    // A path the function built with $(...), which drops its trailing newlines
    private static byte[] Substituted(string path)
    {
        return Bytes(path).AsSpan().TrimEnd(NEWLINE).ToArray();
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
}
