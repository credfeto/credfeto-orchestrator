using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The reads of the NuGet feed responses the self-install takes apart (#252, main-loop slice 25): what the jq filters
// of _self_install_newest_version and _self_install_published_sha512 (lib/self-install) print for the feed's version
// index, the registration leaf and the catalog entry. Like GitHubResponses, each answers only for a response whose every
// value it reads has a shape the answer is certain for; anything else is refused (null with the reason) and the shell
// runs its jq filter instead. The feed requests stay in the shell.
public static class FeedResponses
{
    private const char NEW_LINE = '\n';

    private const string NEWEST_PRERELEASE_VERSION = "newest-prerelease-version";
    private const string NEWEST_STABLE_VERSION = "newest-stable-version";
    private const string CATALOG_ENTRY_URL = "catalog-entry-url";
    private const string PACKAGE_SHA512 = "package-sha512";

    private const string MAIN_SUFFIX = "-main";

    // A version part jq's tonumber reads exactly: at most 15 digits once leading zeros are dropped
    private const int MAX_PART_DIGITS = 15;

    // The fields ResponseField reads, sorted
    public static IReadOnlyList<string> FieldNames { get; } =
    [CATALOG_ENTRY_URL, NEWEST_PRERELEASE_VERSION, NEWEST_STABLE_VERSION, PACKAGE_SHA512];

    public static bool IsField(string field)
    {
        return FieldNames.Contains(value: field, comparer: StringComparer.Ordinal);
    }

    // The named field of the response as the self-install's jq filter prints it with -r
    public static string? ResponseField(string response, string field, out string problem)
    {
        if (!IsField(field))
        {
            problem = "there is no field " + field;

            return null;
        }

        JqValue? root = BoardWrites.Parse(json: response, problem: out problem);

        if (root is null)
        {
            return null;
        }

        if (root.Kind != JqKind.DICTIONARY)
        {
            return Refuse(problem: out problem, reason: "the response is " + root.TypeName() + ", not an object");
        }

        return field switch
        {
            NEWEST_PRERELEASE_VERSION => NewestVersion(root: root, prerelease: true, problem: out problem),
            NEWEST_STABLE_VERSION => NewestVersion(root: root, prerelease: false, problem: out problem),
            CATALOG_ENTRY_URL => CatalogEntryUrl(root: root, problem: out problem),
            _ => PackageSha512(root: root, problem: out problem),
        };
    }

    // _self_install_newest_version over the flat container's index.json:
    //   [.versions[]? | strings | ascii_downcase | select(test($pattern))]
    //   | if length == 0 then empty else max_by(sub("-main$"; "") | split(".") | map(tonumber)) end
    // with $pattern ^[0-9]+([.][0-9]+){0,3}-main$ for prerelease and ^[0-9]+([.][0-9]+){0,3}$ for stable. Refused: a
    // versions value that is not an array (or missing), a version string holding a control character or a lone
    // surrogate (jq's $ also matches before a final newline), a part too long for tonumber to read exactly, and two
    // different versions with the same numbers (max_by's pick between them is jq's own)
    private static string? NewestVersion(JqValue root, bool prerelease, out string problem)
    {
        JqValue versions = JqOps.Field(value: root, name: "versions");

        if (versions.Kind == JqKind.NULL)
        {
            problem = string.Empty;

            return string.Empty;
        }

        if (versions.Kind != JqKind.ARRAY)
        {
            return Refuse(problem: out problem, reason: "the versions are " + versions.TypeName() + ", not an array");
        }

        string? newest = null;
        IReadOnlyList<string>? newestKey = null;

        foreach (JqValue item in versions.Items)
        {
            if (item.Kind != JqKind.TEXT)
            {
                continue;
            }

            if (item.Text.Any(char.IsControl) || !WorkItemFields.IsWellFormed(item.Text))
            {
                return Refuse(problem: out problem, reason: "a version holds a control character or a lone surrogate");
            }

            string version = AsciiDowncase(item.Text);
            IReadOnlyList<string>? key = VersionKey(version: version, prerelease: prerelease);

            if (key is null)
            {
                continue;
            }

            if (key.Any(part => part.Length > MAX_PART_DIGITS))
            {
                return Refuse(problem: out problem, reason: "a version part is too long to compare as a number");
            }

            int order = newestKey is null ? 1 : CompareKeys(left: key, right: newestKey);

            if (order == 0 && !StringComparer.Ordinal.Equals(x: version, y: newest))
            {
                return Refuse(problem: out problem, reason: "two versions have the same numbers");
            }

            if (order > 0)
            {
                newest = version;
                newestKey = key;
            }
        }

        problem = string.Empty;

        return newest is null ? string.Empty : newest + NEW_LINE;
    }

    // The version's numbers with leading zeros dropped, or null when it is not the channel's form: digits in one to
    // four dot-separated parts, then -main for prerelease and nothing for stable
    private static IReadOnlyList<string>? VersionKey(string version, bool prerelease)
    {
        string numbers;

        if (prerelease)
        {
            if (!version.EndsWith(value: MAIN_SUFFIX, comparisonType: StringComparison.Ordinal))
            {
                return null;
            }

            numbers = version[..^MAIN_SUFFIX.Length];
        }
        else
        {
            numbers = version;
        }

        string[] parts = numbers.Split('.');

        if (parts.Length > 4 || parts.Any(part => part.Length == 0 || !part.All(char.IsAsciiDigit)))
        {
            return null;
        }

        return [.. parts.Select(part => part.TrimStart('0'))];
    }

    // Compares two keys as jq compares arrays of numbers: part by part, then the shorter first. Parts have no leading
    // zeros, so a longer part is the larger number and equal lengths compare as text
    private static int CompareKeys(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        for (int index = 0; index < Math.Min(val1: left.Count, val2: right.Count); index++)
        {
            int order = left[index].Length.CompareTo(right[index].Length);

            if (order == 0)
            {
                order = StringComparer.Ordinal.Compare(x: left[index], y: right[index]);
            }

            if (order != 0)
            {
                return order;
            }
        }

        return left.Count.CompareTo(right.Count);
    }

    // jq's ascii_downcase: A-Z to a-z, every other character as it is
    private static string AsciiDowncase(string text)
    {
        return string.Create(length: text.Length, state: text, action: static (span, source) =>
        {
            for (int index = 0; index < source.Length; index++)
            {
                char c = source[index];
                span[index] = char.IsAsciiLetterUpper(c) ? (char)(c + ('a' - 'A')) : c;
            }
        });
    }

    // _self_install_published_sha512's registration leaf read:
    //   .catalogEntry | if type == "object" then .["@id"] else . end | strings
    private static string? CatalogEntryUrl(JqValue root, out string problem)
    {
        JqValue entry = JqOps.Field(value: root, name: "catalogEntry");

        if (entry.Kind == JqKind.DICTIONARY)
        {
            entry = JqOps.Field(value: entry, name: "@id");
        }

        return LineOrNothing(value: entry, name: "the catalog entry", problem: out problem);
    }

    // _self_install_published_sha512's catalog entry read:
    //   select(.packageHashAlgorithm == "SHA512") | .packageHash | strings
    private static string? PackageSha512(JqValue root, out string problem)
    {
        JqValue algorithm = JqOps.Field(value: root, name: "packageHashAlgorithm");

        if (algorithm.Kind != JqKind.TEXT || !StringComparer.Ordinal.Equals(x: algorithm.Text, y: "SHA512"))
        {
            problem = string.Empty;

            return string.Empty;
        }

        return LineOrNothing(
            value: JqOps.Field(value: root, name: "packageHash"),
            name: "the package hash",
            problem: out problem
        );
    }

    // A string as jq -r prints it, one line ended by a newline, or nothing for any other value (strings drops it);
    // refused when the string holds a control character or a lone surrogate
    private static string? LineOrNothing(JqValue value, string name, out string problem)
    {
        if (value.Kind != JqKind.TEXT)
        {
            problem = string.Empty;

            return string.Empty;
        }

        if (value.Text.Any(char.IsControl) || !WorkItemFields.IsWellFormed(value.Text))
        {
            return Refuse(problem: out problem, reason: name + " holds a control character or a lone surrogate");
        }

        problem = string.Empty;

        return value.Text + NEW_LINE;
    }

    private static string? Refuse(out string problem, string reason)
    {
        problem = reason;

        return null;
    }
}
