using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Discovery;

// The per-item gate of oneshot's item scan (#252): for each item of the priorities list, in order, whether the loop
// goes on with it ("ok") or skips it before touching anything, as the shell's checks decide: "bad-id" when the id is
// not a whole number ([[ =~ ^[0-9]+$ ]]), "bad-type" when the itemType is neither Issue nor PullRequest, "bad-repo"
// when the repository is not owner/name, and "skip-setting" when the repository is listed in ORCHESTRATOR_SKIP_REPOS
// (repo_skipped_by_setting). The fields are read as discovery work-items reads them. It prints, each ended by a NUL,
// how many of the setting's entries are not owner/name, those entries in order, and then one gate an item
public static class ItemGates
{
    public const string OK = "ok";
    public const string BAD_ID = "bad-id";
    public const string BAD_TYPE = "bad-type";
    public const string BAD_REPO = "bad-repo";
    public const string SKIP_SETTING = "skip-setting";

    private const char NUL = '\0';
    private const char NEW_LINE = '\n';
    private const char COMMA = ',';
    private const int FIELDS_PER_ITEM = 4;

    // Returns what to print, or null with the reason when the shell must check the items itself: whenever
    // discovery work-items refuses the list, and when the id, itemType, repository or the setting holds a character
    // that is not ASCII, because the shell's bracket ranges and its ${repo,,} lower-casing follow the locale
    public static string? Render(string items, string skipRepos, out string problem)
    {
        if (!IsAscii(skipRepos))
        {
            problem = "ORCHESTRATOR_SKIP_REPOS holds a character that is not ASCII, which the shell reads by locale";

            return null;
        }

        IReadOnlyList<string>? fields = WorkItemFields.Read(items: items, problem: out problem);

        if (fields is null)
        {
            return null;
        }

        for (int index = 0; index < fields.Count; index++)
        {
            if (index % FIELDS_PER_ITEM != FIELDS_PER_ITEM - 1 && !IsAscii(fields[index]))
            {
                problem =
                    "an item's id, itemType or repository holds a character that is not ASCII, which the shell reads by locale";

                return null;
            }
        }

        HashSet<string> skipped = [with(StringComparer.Ordinal)];
        List<string> ignored = ReadSetting(skipRepos: skipRepos, skipped: skipped);
        StringBuilder builder = new();
        builder.Append(ignored.Count.ToString(provider: CultureInfo.InvariantCulture)).Append(NUL);

        foreach (string entry in ignored)
        {
            builder.Append(entry).Append(NUL);
        }

        for (int index = 0; index < fields.Count; index += FIELDS_PER_ITEM)
        {
            builder
                .Append(
                    Gate(id: fields[index], type: fields[index + 1], repository: fields[index + 2], skipped: skipped)
                )
                .Append(NUL);
        }

        problem = string.Empty;

        return builder.ToString();
    }

    // The setting's owner/name entries, lower-cased into skipped, and the other entries, in order, as the result
    private static List<string> ReadSetting(string skipRepos, HashSet<string> skipped)
    {
        List<string> ignored = [];

        foreach (string entry in SplitSetting(skipRepos))
        {
            if (IsRepository(entry))
            {
                skipped.Add(entry.ToLowerInvariant());
            }
            else
            {
                ignored.Add(entry);
            }
        }

        return ignored;
    }

    private static string Gate(string id, string type, string repository, HashSet<string> skipped)
    {
        if (!IsWholeNumber(id))
        {
            return BAD_ID;
        }

        if (
            !StringComparer.Ordinal.Equals(x: type, y: "Issue")
            && !StringComparer.Ordinal.Equals(x: type, y: "PullRequest")
        )
        {
            return BAD_TYPE;
        }

        if (!IsRepository(repository))
        {
            return BAD_REPO;
        }

        return skipped.Contains(repository.ToLowerInvariant()) ? SKIP_SETTING : OK;
    }

    // What IFS=$' \t\n,' read -r -d '' -a gives for the setting fed as a here-string (which adds a newline): space, tab
    // and newline runs only separate fields and are dropped at both ends, while each comma ends a field, so two commas
    // in a row or a leading comma give an empty entry and a trailing comma does not
    public static IReadOnlyList<string> SplitSetting(string setting)
    {
        string text = setting + NEW_LINE;
        List<string> entries = [];
        int index = SkipWhitespace(text: text, index: 0);

        while (index < text.Length)
        {
            int start = index;

            while (index < text.Length && !IsSeparator(text[index]))
            {
                index++;
            }

            entries.Add(text[start..index]);

            if (index >= text.Length)
            {
                break;
            }

            index = SkipWhitespace(text: text, index: index);

            if (index < text.Length && text[index] == COMMA)
            {
                index = SkipWhitespace(text: text, index: index + 1);
            }
        }

        return entries;
    }

    private static int SkipWhitespace(string text, int index)
    {
        while (index < text.Length && IsWhitespace(text[index]))
        {
            index++;
        }

        return index;
    }

    private static bool IsWhitespace(char value)
    {
        return value is ' ' or '\t' or NEW_LINE;
    }

    private static bool IsSeparator(char value)
    {
        return IsWhitespace(value) || value == COMMA;
    }

    private static bool IsWholeNumber(string value)
    {
        return value.Length != 0 && value.All(char.IsAsciiDigit);
    }

    // ^[a-zA-Z0-9][a-zA-Z0-9._-]*/[a-zA-Z0-9_][a-zA-Z0-9._-]*$ over the whole value
    private static bool IsRepository(string value)
    {
        int slash = value.IndexOf('/', StringComparison.Ordinal);

        if (slash <= 0 || slash == value.Length - 1)
        {
            return false;
        }

        string owner = value[..slash];
        string name = value[(slash + 1)..];

        return char.IsAsciiLetterOrDigit(owner[0])
            && IsRest(owner)
            && (char.IsAsciiLetterOrDigit(name[0]) || name[0] == '_')
            && IsRest(name);
    }

    private static bool IsRest(string part)
    {
        for (int index = 1; index < part.Length; index++)
        {
            char character = part[index];

            if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAscii(string value)
    {
        return value.All(char.IsAscii);
    }
}
