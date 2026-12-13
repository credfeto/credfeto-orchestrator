using System;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// Picks how bash's [[ =~ ^[0-9]+$ ]] reads a counter file in the caller's locale, from the effective LC_CTYPE and
// LC_COLLATE names lib/state passes (--ctype "${LC_ALL:-${LC_CTYPE:-${LANG:-}}}" and the same for --collate), or null
// for a locale the tool does not know (or no names given), where only ASCII text is answered. Probed with regcomp and
// regexec (bash 5.3, glibc 2.44) over every code point up to U+1FFFFF and over every byte: with LC_CTYPE C or POSIX
// (or unset) [0-9] takes the ASCII digits alone, whatever the collation; a UTF-8 LC_CTYPE (C.UTF-8, en_US or en_GB)
// with C or C.UTF-8 collation also takes only them; with en_US or en_GB collation it takes the 1,040 non-ASCII
// characters EnglishCharacterRanges holds as well.
public static class StateTextLocales
{
    public static GitTextLocale? From(string? ctype, string? collate)
    {
        if (ctype is null || collate is null)
        {
            return null;
        }

        Kind collation = KindOf(collate);

        if (collation == Kind.UNKNOWN)
        {
            return null;
        }

        return KindOf(ctype) switch
        {
            Kind.C => GitTextLocale.BYTES,
            Kind.C_UTF8 or Kind.ENGLISH => collation == Kind.ENGLISH ? GitTextLocale.UTF8_ENGLISH : GitTextLocale.UTF8,
            _ => null,
        };
    }

    // Whether bash's read takes the text as UTF-8 characters (read_mbchar) in the caller's effective LC_CTYPE: false
    // for C and POSIX (or unset), true for C.UTF-8, en_US and en_GB, null for a locale the tool does not know or none
    public static bool? IsUtf8(string? ctype)
    {
        if (ctype is null)
        {
            return null;
        }

        return KindOf(ctype) switch
        {
            Kind.C => false,
            Kind.C_UTF8 or Kind.ENGLISH => true,
            _ => null,
        };
    }

    // Whether [[ < ]]'s strcoll orders by en_US's (and en_GB's) collation in the caller's effective LC_COLLATE: false
    // for C, POSIX and C.UTF-8 (byte order), true for en_US and en_GB, null for a locale the tool does not know or none
    public static bool? IsEnglishCollation(string? collate)
    {
        if (collate is null)
        {
            return null;
        }

        return KindOf(collate) switch
        {
            Kind.C or Kind.C_UTF8 => false,
            Kind.ENGLISH => true,
            _ => null,
        };
    }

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

        // en_US or en_GB, then .UTF-8 or .utf8
        return
            name.Length > 5
            && IsOneOf(name: name[..5], first: "en_US", second: "en_GB")
            && IsOneOf(name: name[5..], first: ".UTF-8", second: ".utf8")
            ? Kind.ENGLISH
            : Kind.UNKNOWN;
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
    }
}
