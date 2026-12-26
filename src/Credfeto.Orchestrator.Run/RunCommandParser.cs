using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// run check --oneshot <path> --ignored-signals <hex> --blocked-signals <hex> --open-files <n|unlimited>
//     [--start-up --command <text> --env-file <path> --oneshot-dir <dir> --checkout-dir <dir> --user <name>
//      --state-dir <dir> --config-dir <dir> --work <dir> --retention-days <n> --status-url <url> --mcp-url <url>
//      --login-attempts <n> --login-delay <n> --priorities-url <url> --priorities-attempts <n>
//      --priorities-delay <n> [--component <name>]... [--serious-impact <impact>]...
//      [--outage-status <status>]... [--owner <owner>] [--path <PATH>] [--home <HOME>] [--ssh-auth-sock <path>]]
//     [--child [--loop [--pr-read [--pr-blocked [--pr-blocked-side [--pr-blocked-notice]] [--pr-standoff [--pr-rest]]]]]]
//     -- <arg>...
// run exec  (the same)
// oneshot (lib/pinned-exec, exec_oneshot_through_tool) asks run check, which only answers "ready" for arguments run exec
// would take, then execs the tool with run exec, which runs that oneshot again with the arguments after "--"
// (#252). --start-up (slice 110 of ~119) makes run exec first run the start-up checks main ran next (StartUpChecks),
// given the values bash used for them; it takes no value. --state-dir and --owner (slice 111 of ~119) are the state
// directory and the owner the stale-checkout check's Discord notice uses; --config-dir (slice 112 of ~120) the
// directory validate_config checks; --work (slice 113 of ~120) the WORK directory the disk-space guard reads (it may
// be empty, as bash's ${WORK:-} may); --retention-days (slice 114 of ~122) the SESSION_DENIALS_RETENTION_DAYS the daily
// digest after the run lock uses; --status-url, --component, --serious-impact and --outage-status (slice 115 of ~122)
// the GITHUB_STATUS_URL and the three lists the GitHub health gate reads with, --mcp-url the ORCHESTRATOR_CFWF_MCP_URL
// the tool's GitHub reads are run with, and --login-attempts and --login-delay the GH_USER_RETRY_ATTEMPTS and
// GH_USER_RETRY_DELAY_SECS the login lookup retries with (the three lists may be given any number of times, in order,
// and the URLs may be empty); --priorities-url, --priorities-attempts and --priorities-delay (slice 116 of ~122) the
// PRIORITIES_URL, PRIORITIES_FETCH_RETRY_ATTEMPTS and PRIORITIES_FETCH_RETRY_DELAY_SECS the work queue is read with.
// --child (slice 117 of ~123) takes no value: run exec then starts that oneshot as its child and waits for it, instead
// of replacing itself with it. --loop (slice 118 of ~123) takes no value and needs --child and --start-up: run exec
// then drives that oneshot's per-item loop over the work queue it read (LoopSkeleton). --pr-read (slice 119 of ~126)
// takes no value and needs --loop: the run then also reads a pull request item's pull request for that loop
// (PullRequestRead). --pr-blocked (slice 120 of ~127) takes no value and needs --pr-read: the run then also takes the
// Blocked step of a pull request it read (PullRequestBlocked). --pr-blocked-side (slice 121 of ~128) takes no value and
// needs --pr-blocked: the run then also takes the Blocked side of a pull request whose Blocked step it found Blocked
// (PullRequestBlockedSide). --pr-blocked-notice (slice 122 of ~128) takes no value and needs --pr-blocked-side: the run
// then also takes the Discord blocked notice of a pull request whose Blocked side it left Blocked
// (PullRequestBlockedNotice). --pr-standoff (slice 123 of ~132) takes no value and needs --pr-blocked: the run then
// also takes the stand-off check of a pull request whose Blocked step it answered unblocked (PullRequestStandOff).
// --pr-rest (slice 124 of ~128) takes no value and needs --pr-standoff: the run then also takes the rest of the direct
// pull-request path of a pull request whose stand-off check it answered none (PullRequestRest). --issue-path (slice 125
// of 128) takes no value and needs --loop: the run then also takes an Issue's path from its fingerprint on (IssuePath).
// Bash hands the tick only to a tool that lists them.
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

    private const string CHILD = "--child";

    private const string LOOP = "--loop";

    private const string PR_READ = "--pr-read";

    private const string PR_BLOCKED = "--pr-blocked";

    private const string PR_BLOCKED_SIDE = "--pr-blocked-side";

    private const string PR_BLOCKED_NOTICE = "--pr-blocked-notice";

    private const string PR_STANDOFF = "--pr-standoff";

    private const string PR_REST = "--pr-rest";

    private const string ISSUE_PATH = "--issue-path";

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

    private const string STATUS_URL = "--status-url";

    private const string MCP_URL = "--mcp-url";

    private const string LOGIN_ATTEMPTS = "--login-attempts";

    private const string LOGIN_DELAY = "--login-delay";

    private const string PRIORITIES_URL = "--priorities-url";

    private const string PRIORITIES_ATTEMPTS = "--priorities-attempts";

    private const string PRIORITIES_DELAY = "--priorities-delay";

    private const string COMPONENT = "--component";

    private const string SERIOUS_IMPACT = "--serious-impact";

    private const string OUTAGE_STATUS = "--outage-status";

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
        STATUS_URL,
        MCP_URL,
        LOGIN_ATTEMPTS,
        LOGIN_DELAY,
        PRIORITIES_URL,
        PRIORITIES_ATTEMPTS,
        PRIORITIES_DELAY,
    ];

    private static readonly string[] StartUpOptional = [OWNER, PATH, HOME, SSH_AUTH_SOCK];

    // Start-up options given any number of times, each value kept in order
    private static readonly string[] StartUpRepeated = [COMPONENT, SERIOUS_IMPACT, OUTAGE_STATUS];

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
        LOGIN_ATTEMPTS,
        LOGIN_DELAY,
        PRIORITIES_ATTEMPTS,
        PRIORITIES_DELAY,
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
    // --config-dir, --work, --retention-days and (slice 115 of ~122) --status-url, --mcp-url, --login-attempts,
    // --login-delay, --component, --serious-impact and --outage-status, and (slice 116 of ~122) --priorities-url,
    // --priorities-attempts and --priorities-delay, and (slice 117 of ~123) --child, and (slice 118 of ~123) --loop, and
    // (slice 119 of ~126) --pr-read, and (slice 120 of ~127) --pr-blocked, and (slice 121 of ~128) --pr-blocked-side, and
    // (slice 122 of ~128) --pr-blocked-notice, and (slice 123 of ~132) --pr-standoff, and
    // (slice 124 of ~128) --pr-rest
    public static IReadOnlyList<string> OptionNames { get; } =
    [
        Check + " " + CHILD,
        Check + " " + COMPONENT,
        Check + " " + CONFIG_DIR,
        Check + " " + ISSUE_PATH,
        Check + " " + LOGIN_ATTEMPTS,
        Check + " " + LOGIN_DELAY,
        Check + " " + LOOP,
        Check + " " + MCP_URL,
        Check + " " + OUTAGE_STATUS,
        Check + " " + OWNER,
        Check + " " + PRIORITIES_ATTEMPTS,
        Check + " " + PRIORITIES_DELAY,
        Check + " " + PRIORITIES_URL,
        Check + " " + PR_BLOCKED,
        Check + " " + PR_BLOCKED_NOTICE,
        Check + " " + PR_BLOCKED_SIDE,
        Check + " " + PR_READ,
        Check + " " + PR_REST,
        Check + " " + PR_STANDOFF,
        Check + " " + RETENTION_DAYS,
        Check + " " + SERIOUS_IMPACT,
        Check + " " + START_UP,
        Check + " " + STATE_DIR,
        Check + " " + STATUS_URL,
        Check + " " + WORK,
        Exec + " " + CHILD,
        Exec + " " + COMPONENT,
        Exec + " " + CONFIG_DIR,
        Exec + " " + ISSUE_PATH,
        Exec + " " + LOGIN_ATTEMPTS,
        Exec + " " + LOGIN_DELAY,
        Exec + " " + LOOP,
        Exec + " " + MCP_URL,
        Exec + " " + OUTAGE_STATUS,
        Exec + " " + OWNER,
        Exec + " " + PRIORITIES_ATTEMPTS,
        Exec + " " + PRIORITIES_DELAY,
        Exec + " " + PRIORITIES_URL,
        Exec + " " + PR_BLOCKED,
        Exec + " " + PR_BLOCKED_NOTICE,
        Exec + " " + PR_BLOCKED_SIDE,
        Exec + " " + PR_READ,
        Exec + " " + PR_REST,
        Exec + " " + PR_STANDOFF,
        Exec + " " + RETENTION_DAYS,
        Exec + " " + SERIOUS_IMPACT,
        Exec + " " + START_UP,
        Exec + " " + STATE_DIR,
        Exec + " " + STATUS_URL,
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
        Dictionary<string, List<int>> lists = [with(StringComparer.Ordinal)];
        int index = ReadOptions(args: args, values: values, lists: lists, flags: out RunFlags flags, error: out error);

        if (index < 0)
        {
            return null;
        }

        if (index >= args.Count)
        {
            return Fail($"{END_OF_OPTIONS} must come before oneshot's arguments", error: out error);
        }

        string? needs = Needs(flags);

        if (needs is not null)
        {
            return Fail(needs, error: out error);
        }

        RunCommand? command = Build(
            args: args,
            values: values,
            repeated: lists,
            arguments: index + 1,
            startUp: flags.StartUp,
            error: out error
        );

        return command is null ? null : WithFlags(command: command, flags: flags);
    }

    // The command with the options that take no value as given
    private static RunCommand WithFlags(RunCommand command, RunFlags flags)
    {
        return command with
        {
            Child = flags.Child,
            Loop = flags.Loop,
            PrRead = flags.PrRead,
            PrBlocked = flags.PrBlocked,
            PrBlockedSide = flags.PrBlockedSide,
            PrBlockedNotice = flags.PrBlockedNotice,
            PrStandOff = flags.PrStandOff,
            PrRest = flags.PrRest,
            IssuePath = flags.IssuePath,
        };
    }

    // Why the options that take no value cannot be given together, or null when they can: --loop needs --child and
    // --start-up, --pr-read needs --loop, --pr-blocked needs --pr-read, --pr-blocked-side needs --pr-blocked and
    // --pr-blocked-notice needs --pr-blocked-side, --pr-standoff needs --pr-blocked and --pr-rest needs --pr-standoff
    private static string? Needs(RunFlags flags)
    {
        if (flags.Loop && !(flags.Child && flags.StartUp))
        {
            return $"{LOOP} needs {CHILD} and {START_UP}";
        }

        if (flags.IssuePath && !flags.Loop)
        {
            return $"{ISSUE_PATH} needs {LOOP}";
        }

        bool readWithoutLoop = flags.PrRead && !flags.Loop;
        bool blockedWithoutRead = flags.PrBlocked && !flags.PrRead;
        bool sideWithoutBlocked = flags.PrBlockedSide && !flags.PrBlocked;
        bool noticeWithoutSide = flags.PrBlockedNotice && !flags.PrBlockedSide;
        bool standOffWithoutBlocked = flags.PrStandOff && !flags.PrBlocked;
        bool restWithoutStandOff = flags.PrRest && !flags.PrStandOff;

        (bool Read, bool Blocked, bool Side, bool Notice, bool StandOff, bool Remainder) needs = (
            readWithoutLoop,
            blockedWithoutRead,
            sideWithoutBlocked,
            noticeWithoutSide,
            standOffWithoutBlocked,
            restWithoutStandOff
        );

        return needs switch
        {
            (true, _, _, _, _, _) => $"{PR_READ} needs {LOOP}",
            (false, true, _, _, _, _) => $"{PR_BLOCKED} needs {PR_READ}",
            (false, false, true, _, _, _) => $"{PR_BLOCKED_SIDE} needs {PR_BLOCKED}",
            (false, false, false, true, _, _) => $"{PR_BLOCKED_NOTICE} needs {PR_BLOCKED_SIDE}",
            (false, false, false, false, true, _) => $"{PR_STANDOFF} needs {PR_BLOCKED}",
            (false, false, false, false, false, true) => $"{PR_REST} needs {PR_STANDOFF}",
            _ => null,
        };
    }

    // Reads the options before "--" into values (and lists, for those given any number of times) and the seven that take
    // no value into flags: where "--" is, or -1 with why not
    private static int ReadOptions(
        IReadOnlyList<string> args,
        Dictionary<string, int> values,
        Dictionary<string, List<int>> lists,
        out RunFlags flags,
        out string error
    )
    {
        int index = 2;
        flags = new();
        error = string.Empty;

        while (index < args.Count && !StringComparer.Ordinal.Equals(x: args[index], y: END_OF_OPTIONS))
        {
            string option = args[index];

            bool? flag = TakeFlag(option: option, flags: flags);

            if (flag is false)
            {
                return Unread($"{option} given more than once", error: out error);
            }

            if (flag is true)
            {
                ++index;

                continue;
            }

            bool repeats = StartUpRepeated.Contains(value: option, comparer: StringComparer.Ordinal);

            if (!repeats && !IsOption(option))
            {
                return Unread($"unknown option: {option}", error: out error);
            }

            if (index + 1 >= args.Count)
            {
                return Unread($"{option} needs a value", error: out error);
            }

            if (!Take(values: values, repeated: lists, option: option, at: index + 1, repeats: repeats))
            {
                return Unread($"{option} given more than once", error: out error);
            }

            index += 2;
        }

        return index;
    }

    // One of the options that take no value: true when it is one and now set, false when it was given before, null when
    // the option is not one of them
    private static bool? TakeFlag(string option, RunFlags flags)
    {
        bool given;

        if (StringComparer.Ordinal.Equals(x: option, y: START_UP))
        {
            given = flags.StartUp;
            flags.StartUp = true;
        }
        else if (StringComparer.Ordinal.Equals(x: option, y: CHILD))
        {
            given = flags.Child;
            flags.Child = true;
        }
        else if (StringComparer.Ordinal.Equals(x: option, y: LOOP))
        {
            given = flags.Loop;
            flags.Loop = true;
        }
        else if (StringComparer.Ordinal.Equals(x: option, y: PR_READ))
        {
            given = flags.PrRead;
            flags.PrRead = true;
        }
        else
        {
            return TakeBlockedFlag(option: option, flags: flags);
        }

        return !given;
    }

    // TakeFlag for the options of the steps after the Blocked step's: --pr-blocked, --pr-blocked-side,
    // --pr-blocked-notice, --pr-standoff and --pr-rest
    private static bool? TakeBlockedFlag(string option, RunFlags flags)
    {
        bool given;

        switch (option)
        {
            case PR_BLOCKED:
                given = flags.PrBlocked;
                flags.PrBlocked = true;

                break;
            case PR_BLOCKED_SIDE:
                given = flags.PrBlockedSide;
                flags.PrBlockedSide = true;

                break;
            case PR_BLOCKED_NOTICE:
                given = flags.PrBlockedNotice;
                flags.PrBlockedNotice = true;

                break;
            case PR_STANDOFF:
                given = flags.PrStandOff;
                flags.PrStandOff = true;

                break;
            case PR_REST:
                given = flags.PrRest;
                flags.PrRest = true;

                break;
            case ISSUE_PATH:
                given = flags.IssuePath;
                flags.IssuePath = true;

                break;
            default:
                return null;
        }

        return !given;
    }

    private static int Unread(string message, out string error)
    {
        error = message;

        return -1;
    }

    // Keeps where option's value is: one more for an option given any number of times; false for another given twice
    private static bool Take(
        Dictionary<string, int> values,
        Dictionary<string, List<int>> repeated,
        string option,
        int at,
        bool repeats
    )
    {
        if (!repeats)
        {
            return values.TryAdd(key: option, value: at);
        }

        if (!repeated.TryGetValue(key: option, value: out List<int>? indexes))
        {
            indexes = [];
            repeated.Add(key: option, value: indexes);
        }

        indexes.Add(at);

        return true;
    }

    private static RunCommand? Build(
        IReadOnlyList<string> args,
        Dictionary<string, int> values,
        Dictionary<string, List<int>> repeated,
        int arguments,
        bool startUp,
        out string error
    )
    {
        StartUpOptions? startUpOptions = null;

        if (startUp)
        {
            startUpOptions = BuildStartUp(args: args, values: values, repeated: repeated, error: out error);

            if (startUpOptions is null)
            {
                return null;
            }
        }
        else if (Stray(values: values, repeated: repeated) is { } stray)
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
        Dictionary<string, List<int>> repeated,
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
        )
        {
            StatusUrl = values[STATUS_URL],
            McpUrl = values[MCP_URL],
            LoginAttempts = values[LOGIN_ATTEMPTS],
            LoginDelay = values[LOGIN_DELAY],
            PrioritiesUrl = values[PRIORITIES_URL],
            PrioritiesAttempts = values[PRIORITIES_ATTEMPTS],
            PrioritiesDelay = values[PRIORITIES_DELAY],
            Components = Repeated(repeated: repeated, option: COMPONENT),
            SeriousImpacts = Repeated(repeated: repeated, option: SERIOUS_IMPACT),
            OutageStatuses = Repeated(repeated: repeated, option: OUTAGE_STATUS),
        };
    }

    private static IReadOnlyList<int> Repeated(Dictionary<string, List<int>> repeated, string option)
    {
        return repeated.TryGetValue(key: option, value: out List<int>? indexes) ? indexes : [];
    }

    // A start-up option given without --start-up
    private static string? Stray(Dictionary<string, int> values, Dictionary<string, List<int>> repeated)
    {
        return StartUpRequired.Concat(StartUpOptional).FirstOrDefault(values.ContainsKey)
            ?? StartUpRepeated.FirstOrDefault(repeated.ContainsKey);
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
