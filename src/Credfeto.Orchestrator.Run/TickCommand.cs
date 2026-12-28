using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// run tick [--owner <owner>] --checkout-dir <dir> [--oneshot-dir <dir>] (slice 128 of 128 of #252): the whole tick in
// the tool, which the oneshot launcher execs. --owner is main's --owner, checked as main checked it; --checkout-dir is
// ORCHESTRATOR_CHECKOUT_DIR (the checkout the service unit updates) and --oneshot-dir the directory the code that
// runs lives in (BASEDIR, ONESHOT_DIR), the checkout directory when not given. Problem is die's message for arguments
// main would have died for, null when they are usable
[DebuggerDisplay("Owner={Owner}, CheckoutDirectory={CheckoutDirectory}")]
public sealed partial record TickCommand(
    string Owner,
    string CheckoutDirectory,
    string OneshotDirectory,
    string? Problem
)
{
    public const string Name = "tick";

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
        string owner = "";
        string checkout = "";
        string oneshot = "";

        for (int at = 2; at < args.Count; at += 2)
        {
            string option = args[at];
            string value = at + 1 < args.Count ? args[at + 1] : "";

            if (option is not (OWNER or CHECKOUT or ONESHOT))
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

            owner = StringComparer.Ordinal.Equals(x: option, y: OWNER) ? value : owner;
            checkout = StringComparer.Ordinal.Equals(x: option, y: CHECKOUT) ? value : checkout;
            oneshot = StringComparer.Ordinal.Equals(x: option, y: ONESHOT) ? value : oneshot;
        }

        if (checkout.Length == 0)
        {
            return Refused(CHECKOUT + " requires a value");
        }

        return new(
            Owner: owner,
            CheckoutDirectory: checkout,
            OneshotDirectory: oneshot.Length == 0 ? checkout : oneshot,
            Problem: null
        );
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
