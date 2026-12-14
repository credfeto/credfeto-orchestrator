using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Git;

// The list clean_local_git_url_rewrites (lib/git until slice 90 of ~109) unset: the names git config --local
// --name-only --list printed (whatever its status) that grep -iE '\.(insteadof|pushinsteadof)$' keeps, empty lines
// skipped. grep decides a name that is not plain printable ASCII by the locale (in a UTF-8 locale an invalid byte
// makes it report a binary match instead of the line), so such a list is refused.
internal static class GitUrlRewrites
{
    private static readonly SearchValues<byte> Printable = SearchValues.Create([
        (byte)'\n',
        .. Enumerable.Range(start: ' ', count: '~' - ' ' + 1).Select(value => (byte)value),
    ]);

    private static readonly string[] Suffixes = [".insteadof", ".pushinsteadof"];

    public static IReadOnlyList<string> Names(GitResult list)
    {
        ReadOnlySpan<byte> output = list.Output.Span;

        if (output.ContainsAnyExcept(Printable))
        {
            throw new GitRefusedException("a local git config name is not plain printable ASCII");
        }

        return [.. Encoding.ASCII.GetString(output).Split('\n').Where(line => line.Length != 0 && IsRewrite(line))];
    }

    private static bool IsRewrite(string name)
    {
        return Suffixes.Any(suffix => name.EndsWith(value: suffix, comparisonType: StringComparison.OrdinalIgnoreCase));
    }
}
