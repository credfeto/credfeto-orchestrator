using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.GitHub.Api;

// gh's own token for a host when no variable gives one, as gh falls back to it: the oauth_token gh auth login wrote
// under the host's key in hosts.yml ($GH_CONFIG_DIR, else $XDG_CONFIG_HOME/gh, else ~/.config/gh). Only the host's own
// line is read, not a token of another account listed under it; a token gh keeps in the system keyring is not read
public static class GhHostsFile
{
    private const string TOKEN_KEY = "oauth_token:";

    // gh's directory under a config home, and its file
    private const string HOSTS_UNDER_CONFIG = "gh/hosts.yml";

    // Where gh keeps hosts.yml, null when neither HOME nor a config directory is set
    public static string? Path(Func<string, string?> environment)
    {
        if (environment("GH_CONFIG_DIR") is { Length: > 0 } configDirectory)
        {
            return System.IO.Path.Combine(path1: configDirectory, path2: "hosts.yml");
        }

        if (environment("XDG_CONFIG_HOME") is { Length: > 0 } xdg)
        {
            return System.IO.Path.Combine(path1: xdg, path2: HOSTS_UNDER_CONFIG);
        }

        return environment("HOME") is { Length: > 0 } home
            ? System.IO.Path.Combine(path1: home, path2: ".config", path3: HOSTS_UNDER_CONFIG)
            : null;
    }

    // The host's oauth_token in the file's text, null when it has none
    public static string? Token(string text, string host)
    {
        IReadOnlyList<string> lines = text.Replace(oldValue: "\r\n", newValue: "\n", StringComparison.Ordinal)
            .Split('\n');
        int start = FindHost(lines: lines, host: host);

        if (start < 0)
        {
            return null;
        }

        int indent = -1;

        for (int index = start + 1; index < lines.Count && IsIndentedOrBlank(lines[index]); ++index)
        {
            string line = lines[index];
            string trimmed = line.TrimStart(' ');

            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            int depth = line.Length - trimmed.Length;
            indent = indent < 0 ? depth : indent;

            if (depth == indent && trimmed.StartsWith(value: TOKEN_KEY, comparisonType: StringComparison.Ordinal))
            {
                return Value(trimmed[TOKEN_KEY.Length..]);
            }
        }

        return null;
    }

    private static int FindHost(IReadOnlyList<string> lines, string host)
    {
        for (int index = 0; index < lines.Count; ++index)
        {
            string key = lines[index].TrimEnd();

            if (
                key.Length > 0
                && key[^1] == ':'
                && StringComparer.OrdinalIgnoreCase.Equals(x: Unquoted(key[..^1]), y: host)
            )
            {
                return index;
            }
        }

        return -1;
    }

    private static bool IsIndentedOrBlank(string line)
    {
        return line.Length == 0 || line[0] == ' ';
    }

    private static string? Value(string text)
    {
        string value = Unquoted(text.Trim());

        return value.Length == 0 ? null : value;
    }

    private static string Unquoted(string text)
    {
        return text.Length >= 2 && (text[0] == '"' && text[^1] == '"' || text[0] == '\'' && text[^1] == '\'')
            ? text[1..^1]
            : text;
    }
}
