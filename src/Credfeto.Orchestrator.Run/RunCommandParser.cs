using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// run check --oneshot <path> --ignored-signals <hex> --blocked-signals <hex> --open-files <n|unlimited> -- <arg>...
// run exec  (the same)
// oneshot (lib/pinned-exec, exec_oneshot_through_tool) asks run check, which only answers "ready" for arguments run exec
// would take, then execs the tool with run exec, which runs that oneshot again with the arguments after "--" (#252)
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

    private const int MAX_HEX_DIGITS = 16;

    private static readonly string[] Required = [ONESHOT, IGNORED_SIGNALS, BLOCKED_SIGNALS, OPEN_FILES];

    // Every command; the tool's --capabilities lists them
    public static IReadOnlyList<string> Names { get; } = [Check, Exec];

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

        while (index < args.Count && !StringComparer.Ordinal.Equals(x: args[index], y: END_OF_OPTIONS))
        {
            string option = args[index];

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

        return Build(args: args, values: values, arguments: index + 1, error: out error);
    }

    private static RunCommand? Build(
        IReadOnlyList<string> args,
        Dictionary<string, int> values,
        int arguments,
        out string error
    )
    {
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
            OpenFiles: openFiles
        );
    }

    private static bool IsOption(string option)
    {
        return StringComparer.Ordinal.Equals(x: option, y: ONESHOT)
            || StringComparer.Ordinal.Equals(x: option, y: IGNORED_SIGNALS)
            || StringComparer.Ordinal.Equals(x: option, y: BLOCKED_SIGNALS)
            || StringComparer.Ordinal.Equals(x: option, y: OPEN_FILES);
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
}
