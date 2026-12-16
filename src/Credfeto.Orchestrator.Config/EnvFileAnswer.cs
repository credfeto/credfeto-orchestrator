using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Config;

// What load_env_config (lib/core) takes from the orchestrator/.env bytes, as the lines config env prints for it to
// apply: "set NAME=value" for each setting it assigns, in the order the file names them (so a later line wins),
// "warn <message>" where it warns, in the same place, then "export NAME=value" for GH_HOST, GH_ENTERPRISE_TOKEN and,
// for github.com, GH_TOKEN, when the file sets both GH_HOST and GH_TOKEN. Each line is read as bash's
// "while IFS= read -r line || [ -n "$line" ]" reads it: split at newlines, the NUL bytes dropped, the last line kept
// even without a newline; a line counts only when it starts with one of the names and "=", its value loses one
// trailing carriage return and then one pair of surrounding double or single quotes. No value can hold a newline, so
// each printed line is one setting.
public static class EnvFileAnswer
{
    public const string SetPrefix = "set ";

    public const string ExportPrefix = "export ";

    public const string WarnPrefix = "warn ";

    private const byte NEWLINE = (byte)'\n';

    private const byte CARRIAGE_RETURN = (byte)'\r';

    private const byte NUL = 0;

    private const byte DOUBLE_QUOTE = (byte)'"';

    private const byte SINGLE_QUOTE = (byte)'\'';

    private const byte EQUALS = (byte)'=';

    private const string GH_TOKEN = "GH_TOKEN";

    private const string GH_HOST = "GH_HOST";

    private const string CI_CHECK_TIMEOUT = "CI_CHECK_TIMEOUT_MINUTES";

    private const string KB_MCP_TOKEN = "KB_MCP_TOKEN";

    private const string GITHUB = "github.com";

    private const string GITHUB_API = "api.github.com";

    private const string KB_WARNING =
        "KB_MCP_TOKEN in .env holds characters a bearer token cannot contain; ignoring it";

    // The .env names load_env_config reads, in its case order, and the variable each sets (null: kept for the
    // GH_HOST and GH_TOKEN exports)
    private static readonly IReadOnlyList<(string Name, string? Variable)> Keys =
    [
        ("DISCORD_WEBHOOK", "DISCORD_WEBHOOK_URL"),
        ("DISCORD_WEBHOOK_BLOCKED", "DISCORD_WEBHOOK_URL_BLOCKED"),
        ("DISCORD_WEBHOOK_BLOCKED_ISSUE", "DISCORD_WEBHOOK_URL_BLOCKED_ISSUE"),
        ("DISCORD_WEBHOOK_BLOCKED_PR", "DISCORD_WEBHOOK_URL_BLOCKED_PR"),
        ("DISCORD_WEBHOOK_AWAITING_APPROVAL", "DISCORD_WEBHOOK_URL_AWAITING_APPROVAL"),
        ("DISCORD_WEBHOOK_PERMISSIONS", "DISCORD_WEBHOOK_URL_PERMISSIONS"),
        ("DISCORD_WEBHOOK_SLOW_PULL", "DISCORD_WEBHOOK_URL_SLOW_PULL"),
        (GH_TOKEN, null),
        (GH_HOST, null),
        ("GIT_USER_NAME", "GIT_USER_NAME"),
        ("GIT_USER_EMAIL", "GIT_USER_EMAIL"),
        ("GIT_SIGNING_KEY", "GIT_SIGNING_KEY"),
        ("WHITELISTED_USERS", "WHITELISTED_USERS"),
        ("TRUSTED_APPS", "TRUSTED_APPS"),
        (CI_CHECK_TIMEOUT, CI_CHECK_TIMEOUT),
        (KB_MCP_TOKEN, KB_MCP_TOKEN),
        ("ORCHESTRATOR_CONTAINER_MEMORY", "ORCHESTRATOR_CONTAINER_MEMORY"),
        ("ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB", "ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB"),
        ("ORCHESTRATOR_SKIP_REPOS", "ORCHESTRATOR_SKIP_REPOS"),
    ];

    // Every variable a set or export line can name, for the shell to check each line against
    public static IReadOnlyList<string> Variables { get; } = [.. BuildVariables()];

    // The lines for the file's bytes, or null with refusal set when bash's answer depends on the locale: GH_HOST
    // holding a byte outside ASCII, which ${host,,} lower-cases by the locale's rules
    public static byte[]? Answer(ReadOnlySpan<byte> content, out string refusal)
    {
        using MemoryStream output = new();
        byte[]? ghToken = null;
        byte[]? ghHost = null;

        foreach (byte[] line in Lines(content))
        {
            if (!TryMatch(line: line, name: out string? name, variable: out string? variable, value: out byte[] value))
            {
                continue;
            }

            if (StringComparer.Ordinal.Equals(x: name, y: GH_TOKEN))
            {
                ghToken = value;
            }
            else if (StringComparer.Ordinal.Equals(x: name, y: GH_HOST))
            {
                ghHost = value;
            }
            else
            {
                WriteSetting(output: output, variable: variable!, value: value);
            }
        }

        if (ghHost is { Length: > 0 } && ghToken is { Length: > 0 })
        {
            if (!TryNormaliseHost(host: ghHost, normalised: out byte[] host))
            {
                refusal = "GH_HOST in .env holds a character outside ASCII, which bash lower-cases by the locale";

                return null;
            }

            WriteLine(output: output, prefix: ExportPrefix, variable: GH_HOST, value: host);
            WriteLine(output: output, prefix: ExportPrefix, variable: "GH_ENTERPRISE_TOKEN", value: ghToken);

            if (host.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(GITHUB)))
            {
                WriteLine(output: output, prefix: ExportPrefix, variable: GH_TOKEN, value: ghToken);
            }
        }

        refusal = string.Empty;

        return output.ToArray();
    }

    private static IEnumerable<string> BuildVariables()
    {
        foreach ((string _, string? variable) in Keys)
        {
            if (variable is not null)
            {
                yield return variable;
            }
        }

        yield return GH_HOST;
        yield return "GH_ENTERPRISE_TOKEN";
        yield return GH_TOKEN;
    }

    private static void WriteSetting(MemoryStream output, string variable, byte[] value)
    {
        if (StringComparer.Ordinal.Equals(x: variable, y: CI_CHECK_TIMEOUT) && !IsPositiveInteger(value))
        {
            WriteWarning(
                output: output,
                start: CI_CHECK_TIMEOUT + " must be a positive integer; ignoring '",
                value: value,
                end: "'"
            );

            return;
        }

        if (StringComparer.Ordinal.Equals(x: variable, y: KB_MCP_TOKEN) && !IsToken68(value))
        {
            WriteWarning(output: output, start: KB_WARNING, value: [], end: string.Empty);
            WriteLine(output: output, prefix: SetPrefix, variable: KB_MCP_TOKEN, value: []);

            return;
        }

        WriteLine(output: output, prefix: SetPrefix, variable: variable, value: value);
    }

    // The lines as bash's read loop sees them: split at each newline, NUL bytes dropped, a last line without a
    // newline kept when anything is left of it
    private static IEnumerable<byte[]> Lines(ReadOnlySpan<byte> content)
    {
        List<byte[]> lines = [];
        List<byte> current = [];
        bool open = false;

        foreach (byte b in content)
        {
            if (b == NEWLINE)
            {
                lines.Add([.. current]);
                current.Clear();
                open = false;

                continue;
            }

            open = true;

            if (b != NUL)
            {
                current.Add(b);
            }
        }

        if (open && current.Count > 0)
        {
            lines.Add([.. current]);
        }

        return lines;
    }

    private static bool TryMatch(byte[] line, out string? name, out string? variable, out byte[] value)
    {
        foreach ((string key, string? target) in Keys)
        {
            if (!StartsWithKey(line: line, key: key))
            {
                continue;
            }

            name = key;
            variable = target;
            value = Unquote(line.AsSpan(key.Length + 1));

            return true;
        }

        name = null;
        variable = null;
        value = [];

        return false;
    }

    private static bool StartsWithKey(byte[] line, string key)
    {
        if (line.Length <= key.Length || line[key.Length] != EQUALS)
        {
            return false;
        }

        for (int index = 0; index < key.Length; index++)
        {
            if (line[index] != key[index])
            {
                return false;
            }
        }

        return true;
    }

    // val="${val%$'\r'}", then one pair of surrounding double quotes, else single quotes, taken off
    private static byte[] Unquote(ReadOnlySpan<byte> raw)
    {
        ReadOnlySpan<byte> value = raw is [.., CARRIAGE_RETURN] ? raw[..^1] : raw;

        if (value.Length >= 2 && value[0] == DOUBLE_QUOTE && value[^1] == DOUBLE_QUOTE)
        {
            return value[1..^1].ToArray();
        }

        if (value.Length >= 2 && value[0] == SINGLE_QUOTE && value[^1] == SINGLE_QUOTE)
        {
            return value[1..^1].ToArray();
        }

        return value.ToArray();
    }

    // [[ "${val}" =~ ^[1-9][0-9]*$ ]]
    private static bool IsPositiveInteger(byte[] value)
    {
        return value.Length > 0 && value[0] is >= (byte)'1' and <= (byte)'9' && value.All(IsDigit);
    }

    private static bool IsDigit(byte b)
    {
        return b is >= (byte)'0' and <= (byte)'9';
    }

    // Not *[!A-Za-z0-9._~+/=-]*: every byte in the RFC 6750 token68 set (an empty value is too)
    private static bool IsToken68(byte[] value)
    {
        return value.All(IsToken68Character);
    }

    private static bool IsToken68Character(byte b)
    {
        return b
            is >= (byte)'A'
                and <= (byte)'Z'
                or >= (byte)'a'
                and <= (byte)'z'
                or >= (byte)'0'
                and <= (byte)'9'
                or (byte)'.'
                or (byte)'_'
                or (byte)'~'
                or (byte)'+'
                or (byte)'/'
                or (byte)'='
                or (byte)'-';
    }

    // normalize_gh_host: ${host,,}, with api.github.com folded to github.com; only ASCII is lower-cased the same way
    // in every locale
    private static bool TryNormaliseHost(byte[] host, out byte[] normalised)
    {
        byte[] lower = new byte[host.Length];

        for (int index = 0; index < host.Length; index++)
        {
            byte b = host[index];

            if (b >= 0x80)
            {
                normalised = [];

                return false;
            }

            lower[index] = b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + ('a' - 'A')) : b;
        }

        normalised = lower.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(GITHUB_API))
            ? Encoding.ASCII.GetBytes(GITHUB)
            : lower;

        return true;
    }

    private static void WriteWarning(MemoryStream output, string start, byte[] value, string end)
    {
        output.Write(Encoding.ASCII.GetBytes(WarnPrefix + start));
        output.Write(value);
        output.Write(Encoding.ASCII.GetBytes(end));
        output.WriteByte(NEWLINE);
    }

    private static void WriteLine(MemoryStream output, string prefix, string variable, byte[] value)
    {
        output.Write(Encoding.ASCII.GetBytes(prefix + variable + "="));
        output.Write(value);
        output.WriteByte(NEWLINE);
    }
}
