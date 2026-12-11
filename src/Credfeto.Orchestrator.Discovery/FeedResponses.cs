using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The reads of the NuGet feed responses the self-install takes apart (#252, main-loop slice 25): what the jq filters
// of _self_install_newest_version and _self_install_published_sha512 (lib/self-install) print for the feed's version
// index, the registration leaf and the catalog entry. Each runs its filter's steps over the response as jq 1.8.2 runs
// them (JqProgramRun, slice 75 of ~98), so it prints what jq -r prints, and fails (null with the reason) exactly
// where jq exits non-zero. The feed requests stay in the shell.
public static class FeedResponses
{
    private const char NEW_LINE = '\n';

    private const string NEWEST_PRERELEASE_VERSION = "newest-prerelease-version";
    private const string NEWEST_STABLE_VERSION = "newest-stable-version";
    private const string CATALOG_ENTRY_URL = "catalog-entry-url";
    private const string PACKAGE_SHA512 = "package-sha512";

    private const string MAIN_SUFFIX = "-main";
    private const int MOST_PARTS = 4;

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

        JqProgramRun.Program program = field switch
        {
            NEWEST_PRERELEASE_VERSION => static (root, output) =>
                NewestVersion(root: root, prerelease: true, output: output),
            NEWEST_STABLE_VERSION => static (root, output) =>
                NewestVersion(root: root, prerelease: false, output: output),
            CATALOG_ENTRY_URL => CatalogEntryUrl,
            _ => PackageSha512,
        };

        return JqProgramRun.EachText(input: response, program: program, problem: out problem);
    }

    // _self_install_newest_version over the flat container's index.json:
    //   [.versions[]? | strings | ascii_downcase | select(test($pattern))]
    //   | if length == 0 then empty else max_by(sub("-main$"; "") | split(".") | map(tonumber)) end
    // with $pattern ^[0-9]+([.][0-9]+){0,3}-main$ for prerelease and ^[0-9]+([.][0-9]+){0,3}$ for stable. .versions
    // fails on a response that is not an object or null ([]? only spares the iteration); oniguruma's $ also matches
    // before a final newline, so such a version is picked, and then tonumber fails on its last part; tonumber reads
    // digits of any length exactly, and max_by takes the last of the versions with the largest numbers
    private static void NewestVersion(JqValue root, bool prerelease, ICollection<string> output)
    {
        IReadOnlyList<string> versions =
        [
            .. JqBuiltins
                .IterateOptional(JqOps.Field(value: root, name: "versions"))
                .Where(static version => version.Kind == JqKind.TEXT)
                .Select(static version => JqBuiltins.AsciiDowncase(version).Text)
                .Where(version => IsChannelVersion(version: version, prerelease: prerelease)),
        ];

        if (versions.Count == 0)
        {
            return;
        }

        string newest = versions[0];
        IReadOnlyList<string> newestKey = VersionKey(versions[0]);

        foreach (string version in versions.Skip(1))
        {
            IReadOnlyList<string> key = VersionKey(version);

            if (CompareKeys(left: key, right: newestKey) >= 0)
            {
                newest = version;
                newestKey = key;
            }
        }

        output.Add(newest + NEW_LINE);
    }

    // test($pattern): digits in one to four dot-separated parts, then -main for prerelease and nothing for stable,
    // then the end of the text or a newline that ends it
    private static bool IsChannelVersion(string version, bool prerelease)
    {
        string text = EndsInNewLine(version) ? version[..^1] : version;

        if (prerelease)
        {
            if (!text.EndsWith(value: MAIN_SUFFIX, comparisonType: StringComparison.Ordinal))
            {
                return false;
            }

            text = text[..^MAIN_SUFFIX.Length];
        }

        string[] parts = text.Split('.');

        return parts.Length <= MOST_PARTS && parts.All(static part => part.Length != 0 && part.All(char.IsAsciiDigit));
    }

    // sub("-main$"; "") | split(".") | map(tonumber) of a channel version, each number as its digits with the leading
    // zeros dropped; a version ending in a newline keeps it on its last part, which tonumber cannot read
    private static IReadOnlyList<string> VersionKey(string version)
    {
        if (EndsInNewLine(version))
        {
            throw new JqException("string (\"" + version + "\") cannot be parsed as a number");
        }

        string numbers = version.EndsWith(value: MAIN_SUFFIX, comparisonType: StringComparison.Ordinal)
            ? version[..^MAIN_SUFFIX.Length]
            : version;

        return [.. numbers.Split('.').Select(static part => part.TrimStart('0'))];
    }

    private static bool EndsInNewLine(string version)
    {
        return version.Length != 0 && version[^1] == NEW_LINE;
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

    // _self_install_published_sha512's registration leaf read:
    //   .catalogEntry | if type == "object" then .["@id"] else . end | strings
    private static void CatalogEntryUrl(JqValue root, ICollection<string> output)
    {
        JqValue entry = JqOps.Field(value: root, name: "catalogEntry");

        if (entry.Kind == JqKind.DICTIONARY)
        {
            entry = JqOps.Field(value: entry, name: "@id");
        }

        PrintString(value: entry, output: output);
    }

    // _self_install_published_sha512's catalog entry read:
    //   select(.packageHashAlgorithm == "SHA512") | .packageHash | strings
    private static void PackageSha512(JqValue root, ICollection<string> output)
    {
        if (JqBuiltins.Equal(left: JqOps.Field(value: root, name: "packageHashAlgorithm"), right: "SHA512"))
        {
            PrintString(value: JqOps.Field(value: root, name: "packageHash"), output: output);
        }
    }

    // `strings` printed by jq -r: a string as itself on a line, nothing for any other value
    private static void PrintString(JqValue value, ICollection<string> output)
    {
        if (value.Kind == JqKind.TEXT)
        {
            output.Add(JqProgramRun.Raw(value));
        }
    }
}
