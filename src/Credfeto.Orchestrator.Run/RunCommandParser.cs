using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// run check --oneshot <path> --ignored-signals <hex> --blocked-signals <hex> --open-files <n|unlimited>
//     [--start-up --command <text> --env-file <path> --oneshot-dir <dir> --checkout-dir <dir> --user <name>
//      --state-dir <dir> --config-dir <dir> --work <dir> --retention-days <n> [--owner <owner>] [--path <PATH>]
//      [--home <HOME>] [--ssh-auth-sock <path>]] -- <arg>...
// run exec  (the same)
// oneshot (lib/pinned-exec, exec_oneshot_through_tool) asks run check, which only answers "ready" for arguments run exec
// would take, then execs the tool with run exec, which runs that oneshot again with the arguments after "--"
// (#252). --start-up (slice 110 of ~119) makes run exec first run the start-up checks main ran next (StartUpChecks),
// given the values bash used for them; it takes no value. --state-dir and --owner (slice 111 of ~119) are the state
// directory and the owner the stale-checkout check's Discord notice uses; --config-dir (slice 112 of ~120) the
// directory validate_config checks; --work (slice 113 of ~120) the WORK directory the disk-space guard reads (it may
// be empty, as bash's ${WORK:-} may); --retention-days (slice 114 of ~122) the SESSION_DENIALS_RETENTION_DAYS the daily
// digest after the run lock uses. Bash hands the tick only to a tool that lists them.
public static class RunCommandParser
{
    public const string Verb = "run";

    public const string Check = "check";

    public const string Exec = "exec";

    public const string Unlimited = "unlimited";

    private const string ONESHOT = "--oneshot";

    private const string IGNORED_SIGNALS = "--ignored-signals";

    private const string BLOCKED_SIGNALS = "--blocked-signals";

    private const string OPEN_FILES = "--open-files";

    private const string END_OF_OPTIONS = "--";

    private const string START_UP = "--start-up";

    private const string COMMAND = "--command";

    private const string ENV_FILE = "--env-file";

    private const string ONESHOT_DIR = "--oneshot-dir";

    private const string CHECKOUT_DIR = "--checkout-dir";

    private const string USER = "--user";

    private const string PATH = "--path";

    private const string HOME = "--home";

    private const string SSH_AUTH_SOCK = "--ssh-auth-sock";

    private const string STATE_DIR = "--state-dir";

    private const string OWNER = "--owner";

    private const string CONFIG_DIR = "--config-dir";

    private const string WORK = "--work";

    private const string RETENTION_DAYS = "--retention-days";

    private const int MAX_HEX_DIGITS = 16;

    private static readonly string[] Required = [ONESHOT, IGNORED_SIGNALS, BLOCKED_SIGNALS, OPEN_FILES];

    private static readonly string[] StartUpRequired =
    [
        COMMAND,
        ENV_FILE,
        ONESHOT_DIR,
        CHECKOUT_DIR,
        USER,
        STATE_DIR,
        CONFIG_DIR,
        WORK,
        RETENTION_DAYS,
    ];

    private static readonly string[] StartUpOptional = [OWNER, PATH, HOME, SSH_AUTH_SOCK];

    private static readonly string[] NotEmpty =
    [
        COMMAND,
        ENV_FILE,
        ONESHOT_DIR,
        CHECKOUT_DIR,
        STATE_DIR,
        CONFIG_DIR,
        OWNER,
        RETENTION_DAYS,
    ];

    private static readonly string[] Options =
    [
        ONESHOT,
        IGNORED_SIGNALS,
        BLOCKED_SIGNALS,
        OPEN_FILES,
        .. StartUpRequired,
        .. StartUpOptional,
    ];

    // Every command; the tool's --capabilities lists them
    public static IReadOnlyList<string> Names { get; } = [Check, Exec];

    // The options a command took after it shipped, "<command> <option>"; the tool's --capabilities lists them, and
    // oneshot hands the tick over only to a tool that lists run check and run exec with --start-up, --state-dir,
    // --config-dir, --work and --retention-days
    public static IReadOnlyList<string> OptionNames { get; } =
    [
        Check + " " + CONFIG_DIR,
        Check + " " + OWNER,
        Check + " " + RETENTION_DAYS,
        Check + " " + START_UP,
        Check + " " + STATE_DIR,
        Check + " " + WORK,
        Exec + " " + CONFIG_DIR,
        Exec + " " + OWNER,
        Exec + " " + RETENTION_DAYS,
        Exec + " " + START_UP,
        Exec + " " + STATE_DIR,
        Exec + " " + WORK,
    ];

    public static bool IsVerb(IReadOnlyList<string> args)
    {
        return args.Count > 0 && StringComparer.Ordinal.Equals(x: args[0], y: Verb);
    }

    public static RunCommand? Parse(IReadOnlyList<string> args, out string error)
    {
        if (args.Count < 2 || !IsVerb(args))
        {
            error =
                $"expected: {Verb} {Check}|{Exec} {ONESHOT} <path> {IGNORED_SIGNALS} <hex> {BLOCKED_SIGNALS} <hex> {OPEN_FILES} <n|{Unlimited}> {END_OF_OPTIONS} <argument>...";

            return null;
        }

        if (!Names.Contains(value: args[1], comparer: StringComparer.Ordinal))
        {
            return Fail($"unknown run command: {args[1]}", error: out error);
        }

        Dictionary<string, int> values = [with(StringComparer.Ordinal)];
        int index = 2;
        bool startUp = false;

        while (index < args.Count && !StringComparer.Ordinal.Equals(x: args[index], y: END_OF_OPTIONS))
        {
            string option = args[index];

            if (StringComparer.Ordinal.Equals(x: option, y: START_UP))
            {
                if (startUp)
                {
                    return Fail($"{START_UP} given more than once", error: out error);
                }

                startUp = true;
                ++index;

                continue;
            }

            if (!IsOption(option))
            {
                return Fail($"unknown option: {option}", error: out error);
            }

            if (index + 1 >= args.Count)
            {
                return Fail($"{option} needs a value", error: out error);
            }

            if (!values.TryAdd(key: option, value: index + 1))
            {
                return Fail($"{option} given more than once", error: out error);
            }

            index += 2;
        }

        if (index >= args.Count)
        {
            return Fail($"{END_OF_OPTIONS} must come before oneshot's arguments", error: out error);
        }

        return Build(args: args, values: values, arguments: index + 1, startUp: startUp, error: out error);
    }

    private static RunCommand? Build(
        IReadOnlyList<string> args,
        Dictionary<string, int> values,
        int arguments,
        bool startUp,
        out string error
    )
    {
        StartUpOptions? startUpOptions = null;

        if (startUp)
        {
            startUpOptions = BuildStartUp(args: args, values: values, error: out error);

            if (startUpOptions is null)
            {
                return null;
            }
        }
        else if (Stray(values) is { } stray)
        {
            return Fail($"{stray} is taken only with {START_UP}", error: out error);
        }

        string? missing = Required.FirstOrDefault(option => !values.ContainsKey(option));

        if (missing is not null)
        {
            return Fail($"{missing} is required", error: out error);
        }

        int oneshot = values[ONESHOT];

        if (args[oneshot].Length == 0)
        {
            return Fail($"{ONESHOT} needs a path", error: out error);
        }

        if (!TryParseSignals(args[values[IGNORED_SIGNALS]], out ulong ignored))
        {
            return Fail($"{IGNORED_SIGNALS} takes 1 to {MAX_HEX_DIGITS} hex digits", error: out error);
        }

        if (!TryParseSignals(args[values[BLOCKED_SIGNALS]], out ulong blocked))
        {
            return Fail($"{BLOCKED_SIGNALS} takes 1 to {MAX_HEX_DIGITS} hex digits", error: out error);
        }

        if (!TryParseOpenFiles(args[values[OPEN_FILES]], out ulong openFiles))
        {
            return Fail($"{OPEN_FILES} takes a number or {Unlimited}", error: out error);
        }

        error = string.Empty;

        return new(
            Query: args[1],
            Oneshot: oneshot,
            Arguments: arguments,
            IgnoredSignals: ignored,
            BlockedSignals: blocked,
            OpenFiles: openFiles,
            StartUp: startUpOptions
        );
    }

    // The start-up values: the tool command, the .env path, the oneshot, checkout and state directories must not be
    // empty, nor the owner when given (main takes no empty owner); the user and WORK may be (id -un printed nothing), and PATH,
    // HOME and the socket are given only when bash had them
    private static StartUpOptions? BuildStartUp(
        IReadOnlyList<string> args,
        Dictionary<string, int> values,
        out string error
    )
    {
        string? missing = StartUpRequired.FirstOrDefault(option => !values.ContainsKey(option));

        if (missing is not null)
        {
            return FailStartUp($"{missing} is required with {START_UP}", error: out error);
        }

        string? empty = NotEmpty.FirstOrDefault(option =>
            values.TryGetValue(key: option, out int index) && args[index].Length == 0
        );

        if (empty is not null)
        {
            return FailStartUp($"{empty} needs a value that is not empty", error: out error);
        }

        error = string.Empty;

        return new(
            Command: values[COMMAND],
            EnvFile: values[ENV_FILE],
            OneshotDirectory: values[ONESHOT_DIR],
            CheckoutDirectory: values[CHECKOUT_DIR],
            User: values[USER],
            StateDirectory: values[STATE_DIR],
            Owner: Optional(values: values, option: OWNER),
            Path: Optional(values: values, option: PATH),
            Home: Optional(values: values, option: HOME),
            SshAuthSock: Optional(values: values, option: SSH_AUTH_SOCK),
            ConfigDirectory: values[CONFIG_DIR],
            Work: values[WORK],
            RetentionDays: values[RETENTION_DAYS]
        );
    }

    // A start-up option given without --start-up
    private static string? Stray(Dictionary<string, int> values)
    {
        return StartUpRequired.Concat(StartUpOptional).FirstOrDefault(values.ContainsKey);
    }

    private static int? Optional(Dictionary<string, int> values, string option)
    {
        return values.TryGetValue(key: option, out int index) ? index : null;
    }

    private static bool IsOption(string option)
    {
        return Options.Contains(value: option, comparer: StringComparer.Ordinal);
    }

    // Lower-case hex, as /proc/self/status prints a signal set
    private static bool TryParseSignals(string text, out ulong value)
    {
        value = 0;

        if (text.Length is 0 or > MAX_HEX_DIGITS)
        {
            return false;
        }

        if (!text.All(static c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            return false;
        }

        return ulong.TryParse(
            s: text,
            style: NumberStyles.AllowHexSpecifier,
            provider: CultureInfo.InvariantCulture,
            result: out value
        );
    }

    // ASCII digits only, as ulimit -Sn prints the limit, or "unlimited"
    private static bool TryParseOpenFiles(string text, out ulong value)
    {
        if (StringComparer.Ordinal.Equals(x: text, y: Unlimited))
        {
            value = ulong.MaxValue;

            return true;
        }

        value = 0;

        if (text.Length == 0 || !text.All(static c => c is >= '0' and <= '9'))
        {
            return false;
        }

        return ulong.TryParse(
                s: text,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out value
            )
            && value != ulong.MaxValue;
    }

    private static RunCommand? Fail(string message, out string error)
    {
        error = message;

        return null;
    }

    private static StartUpOptions? FailStartUp(string message, out string error)
    {
        error = message;

        return null;
    }
}
