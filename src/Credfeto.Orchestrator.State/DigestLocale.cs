using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// How bash reads and compares the digest marker in the caller's locale: Utf8 whether LC_CTYPE is UTF-8 (read's
// read_mbchar), Regex what [0-9] takes, English whether LC_COLLATE is en_US.UTF-8 or en_GB.UTF-8 ([[ < ]]'s strcoll)
[DebuggerDisplay("Utf8={Utf8}, Regex={Regex}, English={English}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct DigestLocale(bool Utf8, GitTextLocale Regex, bool English)
{
    // Every locale the tool knows, by how it reads the marker: C, C.UTF-8, en_US.UTF-8 and the two mixtures
    public static IReadOnlyList<DigestLocale> All { get; } =
    [
        new(Utf8: false, Regex: GitTextLocale.BYTES, English: false),
        new(Utf8: true, Regex: GitTextLocale.UTF8, English: false),
        new(Utf8: false, Regex: GitTextLocale.BYTES, English: true),
        new(Utf8: true, Regex: GitTextLocale.UTF8_ENGLISH, English: true),
    ];

    // The locale --ctype and --collate name; null when either is not given or not one the tool knows
    public static DigestLocale? From(string? ctype, string? collate)
    {
        if (
            StateTextLocales.IsUtf8(ctype) is not { } utf8
            || StateTextLocales.IsEnglishCollation(collate) is not { } english
            || StateTextLocales.From(ctype: ctype, collate: collate) is not { } regex
        )
        {
            return null;
        }

        return new(Utf8: utf8, Regex: regex, English: english);
    }
}
