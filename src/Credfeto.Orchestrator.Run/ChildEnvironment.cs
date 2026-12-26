using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The environment bash gave a command main ran after load_env_config, from the one it gave the tool (this process's,
// as bytes): the tool's run mark gone (oneshot removes it first), the Discord webhook settings and KB_MCP_TOKEN gone
// (load_env_config unsets them before setting them, so they are no longer exported), a setting bash had exported
// holding what load_env_config gave it (the settings it empties first hold the empty value when no set line gave one),
// the GH_* exports in place or added, in the order they came, SHLVL one above the value bash's exec left (bash lowers it
// by one when it execs a command, here the tool, and its children get its own level) and "_" naming the command's
// path, as bash sets it
public static class ChildEnvironment
{
    private const string SHELL_LEVEL = "SHLVL";

    private static readonly string[] Removed =
    [
        "DISCORD_WEBHOOK_URL",
        "DISCORD_WEBHOOK_URL_BLOCKED",
        "DISCORD_WEBHOOK_URL_BLOCKED_ISSUE",
        "DISCORD_WEBHOOK_URL_BLOCKED_PR",
        "DISCORD_WEBHOOK_URL_AWAITING_APPROVAL",
        "DISCORD_WEBHOOK_URL_PERMISSIONS",
        "DISCORD_WEBHOOK_URL_SLOW_PULL",
        "KB_MCP_TOKEN",
        "ORCHESTRATOR_RUN_EXEC",
    ];

    // The settings load_env_config sets to the empty value before applying the file
    private static readonly string[] Emptied =
    [
        "GIT_USER_NAME",
        "GIT_USER_EMAIL",
        "GIT_SIGNING_KEY",
        "WHITELISTED_USERS",
        "TRUSTED_APPS",
    ];

    public static IReadOnlyList<ReadOnlyMemory<byte>> For(
        IReadOnlyList<ReadOnlyMemory<byte>> inherited,
        EnvSettings settings,
        ReadOnlyMemory<byte> commandPath
    )
    {
        List<ReadOnlyMemory<byte>> environment = [];

        foreach (ReadOnlyMemory<byte> entry in inherited)
        {
            string? name = Name(entry.Span);

            if (name is null || !Removed.Contains(value: name, comparer: StringComparer.Ordinal))
            {
                environment.Add(name is null ? entry : Changed(name: name, entry: entry, settings: settings));
            }
        }

        foreach (EnvExport export in settings.Exports)
        {
            Put(environment: environment, name: export.Name, value: export.Value.Span);
        }

        Put(environment: environment, name: "_", value: commandPath.Span);

        return environment;
    }

    // The entries with each assigned name in the environment (an exported variable) holding its assigned value, in its
    // place; a name not in the environment is not added (bash does not export a variable it assigns)
    public static IReadOnlyList<ReadOnlyMemory<byte>> Assigned(
        IReadOnlyList<ReadOnlyMemory<byte>> inherited,
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> assigned
    )
    {
        if (assigned.Count == 0)
        {
            return inherited;
        }

        return
        [
            .. inherited.Select(entry =>
                Name(entry.Span) is { } name && assigned.TryGetValue(key: name, value: out ReadOnlyMemory<byte> value)
                    ? Entry(name: name, value: value.Span)
                    : entry
            ),
        ];
    }

    // environment with name=value in place of name's entry, or added last when it has none (as bash sets "_")
    public static IReadOnlyList<ReadOnlyMemory<byte>> WithAssignment(
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        string name,
        ReadOnlySpan<byte> value
    )
    {
        List<ReadOnlyMemory<byte>> assigned = [.. environment];
        Put(environment: assigned, name: name, value: value);

        return assigned;
    }

    // name=value before a command (bash's temporary assignment, as lib/github's ORCHESTRATOR_CFWF_MCP_URL="..." before
    // the tool), as bash orders it: the entries it passes on without taking as variables (names that are not shell
    // identifiers), which it puts first, then the assignment, then the rest without name's entry
    public static IReadOnlyList<ReadOnlyMemory<byte>> WithTemporaryAssignment(
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        string name,
        ReadOnlySpan<byte> value
    )
    {
        int first = 0;

        while (first < environment.Count && !IsIdentifier(environment[first].Span))
        {
            ++first;
        }

        return
        [
            .. environment.Take(first),
            Entry(name: name, value: value),
            .. environment.Skip(first).Where(e => !StringComparer.Ordinal.Equals(x: Name(e.Span), y: name)),
        ];
    }

    // Whether the entry's name is a shell identifier (a letter or "_", then letters, digits and "_"), as bash takes one
    // as a variable
    private static bool IsIdentifier(ReadOnlySpan<byte> entry)
    {
        int equals = entry.IndexOf((byte)'=');

        if (equals <= 0 || char.IsAsciiDigit((char)entry[0]))
        {
            return false;
        }

        foreach (byte b in entry[..equals])
        {
            if (!char.IsAsciiLetterOrDigit((char)b) && b != (byte)'_')
            {
                return false;
            }
        }

        return true;
    }

    // An exported setting with the value load_env_config left it with
    private static ReadOnlyMemory<byte> Changed(string name, ReadOnlyMemory<byte> entry, EnvSettings settings)
    {
        if (StringComparer.Ordinal.Equals(x: name, y: SHELL_LEVEL))
        {
            return ShellLevel(entry);
        }

        EnvExport? set = settings.Sets.LastOrDefault(set => StringComparer.Ordinal.Equals(x: set.Name, y: name));

        if (set is not null)
        {
            return Entry(name: name, value: set.Value.Span);
        }

        return Emptied.Contains(value: name, comparer: StringComparer.Ordinal) ? Entry(name: name, value: []) : entry;
    }

    // The environment of a command bash runs without a fork of its own (the one simple command of a $(...) that has no
    // redirection, which the subshell execs): bash's exec writes its level less one, not below 0, so the command gets
    // SHLVL one below the shell's
    public static IReadOnlyList<ReadOnlyMemory<byte>> ExecLevel(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        return [.. environment.Select(LoweredLevel)];
    }

    private static ReadOnlyMemory<byte> LoweredLevel(ReadOnlyMemory<byte> entry)
    {
        string? name = Name(entry.Span);

        if (!StringComparer.Ordinal.Equals(x: name, y: SHELL_LEVEL))
        {
            return entry;
        }

        ReadOnlySpan<byte> value = entry.Span[(SHELL_LEVEL.Length + 1)..];

        if (value.IsEmpty || value.Length > 9 || value.IndexOfAnyExceptInRange((byte)'0', (byte)'9') >= 0)
        {
            return entry;
        }

        int level = int.Parse(utf8Text: value, provider: CultureInfo.InvariantCulture);
        int lowered = Math.Max(val1: 0, val2: level - 1);
        string text = lowered.ToString(CultureInfo.InvariantCulture);
        byte[] digits = Encoding.ASCII.GetBytes(text);

        return Entry(name: SHELL_LEVEL, value: digits);
    }

    // bash's exec writes its level less one, as plain decimal digits; a level of 0 there was 1 (bash puts a level it
    // reads below 0 at 0 and only an inherited negative SHLVL leaves its children at 0, which this does not see)
    private static ReadOnlyMemory<byte> ShellLevel(ReadOnlyMemory<byte> entry)
    {
        ReadOnlySpan<byte> value = entry.Span[(SHELL_LEVEL.Length + 1)..];

        if (value.IsEmpty || value.Length > 9 || value.IndexOfAnyExceptInRange((byte)'0', (byte)'9') >= 0)
        {
            return entry;
        }

        int level = int.Parse(utf8Text: value, provider: CultureInfo.InvariantCulture);

        return Entry(
            name: SHELL_LEVEL,
            value: Encoding.ASCII.GetBytes((level + 1).ToString(CultureInfo.InvariantCulture))
        );
    }

    private static void Put(List<ReadOnlyMemory<byte>> environment, string name, ReadOnlySpan<byte> value)
    {
        byte[] entry = Entry(name: name, value: value);
        int index = environment.FindIndex(e => StringComparer.Ordinal.Equals(x: Name(e.Span), y: name));

        if (index < 0)
        {
            environment.Add(entry);
        }
        else
        {
            environment[index] = entry;
        }
    }

    private static byte[] Entry(string name, ReadOnlySpan<byte> value)
    {
        return [.. Encoding.ASCII.GetBytes(name), (byte)'=', .. value];
    }

    // The name before the first "=", when it is ASCII (every name this changes is); null otherwise
    private static string? Name(ReadOnlySpan<byte> entry)
    {
        int equals = entry.IndexOf((byte)'=');

        return equals < 0 || !Ascii.IsValid(entry[..equals]) ? null : Encoding.ASCII.GetString(entry[..equals]);
    }
}
