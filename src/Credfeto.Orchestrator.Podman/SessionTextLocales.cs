using System;

namespace Credfeto.Orchestrator.Podman;

// Picks the SessionTextLocale for the effective LC_CTYPE and LC_COLLATE names, or null for a locale the tool refuses.
// glibc 2.44 gives C.UTF-8, en_US.UTF-8 and en_GB.UTF-8 the same character decoding, case mapping and spaces, en_US
// and en_GB the same ranges, and C and C.UTF-8 the same ranges (by code point); with LC_CTYPE C the collation makes
// no difference. Other en_XX UTF-8 locales were not probed beyond ASCII. Any other name (Turkish case mapping, another
// collation order) is refused: it changes even ASCII answers.
public static class SessionTextLocales
{
    public static SessionTextLocale? From(string ctype, string collate)
    {
        Kind ctypeKind = KindOf(ctype);
        Kind collateKind = KindOf(collate);

        if (ctypeKind == Kind.UNKNOWN || collateKind == Kind.UNKNOWN)
        {
            return null;
        }

        if (ctypeKind == Kind.OTHER_ENGLISH || collateKind == Kind.OTHER_ENGLISH)
        {
            return SessionTextLocale.ASCII;
        }

        if (ctypeKind == Kind.C)
        {
            return SessionTextLocale.BYTES;
        }

        return collateKind == Kind.ENGLISH ? SessionTextLocale.UTF8_ENGLISH : SessionTextLocale.UTF8;
    }

    // C (C, POSIX, unset or C.UTF-8 for collation, which sorts by code point; for LC_CTYPE, C.UTF-8 is a UTF-8 locale)
    private static Kind KindOf(string name)
    {
        if (name.Length == 0 || IsOneOf(name: name, first: "C", second: "POSIX"))
        {
            return Kind.C;
        }

        if (IsOneOf(name: name, first: "C.UTF-8", second: "C.utf8"))
        {
            return Kind.C_UTF8;
        }

        if (!IsEnglishUtf8(name))
        {
            return Kind.UNKNOWN;
        }

        return IsOneOf(name: name[..5], first: "en_US", second: "en_GB") ? Kind.ENGLISH : Kind.OTHER_ENGLISH;
    }

    // en_XX.UTF-8 or en_XX.utf8
    private static bool IsEnglishUtf8(string name)
    {
        return name.Length >= 10
            && name.StartsWith("en_", StringComparison.Ordinal)
            && char.IsAsciiLetterUpper(name[3])
            && char.IsAsciiLetterUpper(name[4])
            && IsOneOf(name: name[5..], first: ".UTF-8", second: ".utf8");
    }

    private static bool IsOneOf(string name, string first, string second)
    {
        return StringComparer.Ordinal.Equals(x: name, y: first) || StringComparer.Ordinal.Equals(x: name, y: second);
    }

    private enum Kind
    {
        UNKNOWN,
        C,
        C_UTF8,
        ENGLISH,
        OTHER_ENGLISH,
    }
}
