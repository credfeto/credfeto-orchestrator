using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// run tick [--owner <owner>] --checkout-dir <dir> [--oneshot-dir <dir>] (slice 128 of 128 of #252): the whole tick in
// the tool, which the oneshot launcher execs. --owner is main's --owner, checked as main checked it; --checkout-dir is
// ORCHESTRATOR_CHECKOUT_DIR (the checkout the service unit updates) and --oneshot-dir the directory the code that
// runs lives in (BASEDIR, ONESHOT_DIR), the checkout directory when not given. --ignored-signals (SigIgn as a command
// the launcher ran saw it, lower-case hex) and --open-files (ulimit -Sn, digits or unlimited) are the launcher's own
// state, which the commands the tick runs get back (ChildDefaults); null when not given. Problem is die's message for
// arguments main would have died for, null when they are usable
[DebuggerDisplay("Owner={Owner}, CheckoutDirectory={CheckoutDirectory}")]
public sealed partial record TickCommand(
    string Owner,
    string CheckoutDirectory,
    string OneshotDirectory,
    string? Problem
)
{
    public const string Name = "tick";

    private const string IGNORED_SIGNALS = "--ignored-signals";

    private const string OPEN_FILES = "--open-files";

    private static readonly string[] Options = [OWNER, CHECKOUT, ONESHOT, IGNORED_SIGNALS, OPEN_FILES];

    private const string OWNER = "--owner";

    private const string CHECKOUT = "--checkout-dir";

    private const string ONESHOT = "--oneshot-dir";

    public static bool Matches(IReadOnlyList<string> args)
    {
        return args.Count >= 2
            && StringComparer.Ordinal.Equals(x: args[0], y: RunCommandParser.Verb)
            && StringComparer.Ordinal.Equals(x: args[1], y: Name);
    }

    // The arguments after run tick
    public static TickCommand Parse(IReadOnlyList<string> args)
    {
        Dictionary<string, string> values = [with(StringComparer.Ordinal)];

        for (int at = 2; at < args.Count; at += 2)
        {
            string option = args[at];
            string value = at + 1 < args.Count ? args[at + 1] : "";

            if (!Options.Contains(value: option, comparer: StringComparer.Ordinal))
            {
                return Refused("Unknown argument: " + option);
            }

            if (value.Length == 0)
            {
                return Refused(option + " requires a value");
            }

            if (StringComparer.Ordinal.Equals(x: option, y: OWNER) && !OwnerPattern().IsMatch(value))
            {
                return Refused("--owner value contains invalid characters: " + value);
            }

            values[option] = value;
        }

        string checkout = values.GetValueOrDefault(key: CHECKOUT, defaultValue: "");

        if (checkout.Length == 0)
        {
            return Refused(CHECKOUT + " requires a value");
        }

        if (
            LauncherState(values: values, ignoredSignals: out ulong? ignoredSignals, openFiles: out ulong? openFiles) is
            { } problem
        )
        {
            return Refused(problem);
        }

        string oneshot = values.GetValueOrDefault(key: ONESHOT, defaultValue: "");

        return new(
            Owner: values.GetValueOrDefault(key: OWNER, defaultValue: ""),
            CheckoutDirectory: checkout,
            OneshotDirectory: oneshot.Length == 0 ? checkout : oneshot,
            Problem: null
        )
        {
            IgnoredSignals = ignoredSignals,
            OpenFiles = openFiles,
        };
    }

    public ulong? IgnoredSignals { get; init; }

    public ulong? OpenFiles { get; init; }

    // --ignored-signals and --open-files, each null when not given: null when the values given are usable, else die's
    // message
    private static string? LauncherState(
        Dictionary<string, string> values,
        out ulong? ignoredSignals,
        out ulong? openFiles
    )
    {
        ignoredSignals = null;
        openFiles = null;

        if (values.TryGetValue(key: IGNORED_SIGNALS, value: out string? signalsText))
        {
            if (!RunCommandParser.TryParseSignals(text: signalsText, value: out ulong signals))
            {
                return IGNORED_SIGNALS + " value is not a signal set: " + signalsText;
            }

            ignoredSignals = signals;
        }

        if (values.TryGetValue(key: OPEN_FILES, value: out string? limitText))
        {
            if (!RunCommandParser.TryParseOpenFiles(text: limitText, value: out ulong limit))
            {
                return OPEN_FILES + " value is not an open-files limit: " + limitText;
            }

            openFiles = limit;
        }

        return null;
    }

    private static TickCommand Refused(string problem)
    {
        return new(Owner: "", CheckoutDirectory: "", OneshotDirectory: "", Problem: problem);
    }

    [GeneratedRegex(
        pattern: "^[a-zA-Z0-9][a-zA-Z0-9._-]*\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex OwnerPattern();
}
