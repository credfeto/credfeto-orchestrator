using System;

namespace Credfeto.Orchestrator.Git;

// Picks the GitTextLocale for the effective LC_CTYPE (which decides how bytes make characters) and LC_COLLATE (which
// decides what the ranges [A-Za-z] and [0-9] take) names, or null for a pair the tool does not know bash's answers in
public static class GitTextLocales
{
    public static GitTextLocale? From(string ctype, string collate)
    {
        if (IsC(ctype))
        {
            return IsC(collate) ? GitTextLocale.BYTES : null;
        }

        if (!IsCUtf8(ctype) && !IsEnglishUtf8(ctype))
        {
            return null;
        }

        if (IsC(collate) || IsCUtf8(collate))
        {
            return GitTextLocale.UTF8;
        }

        return IsEnglishUtf8(collate) ? GitTextLocale.UTF8_ENGLISH : null;
    }

    private static bool IsC(string name)
    {
        return name.Length == 0 || IsOneOf(name: name, first: "C", second: "POSIX");
    }

    private static bool IsCUtf8(string name)
    {
        return IsOneOf(name: name, first: "C.UTF-8", second: "C.utf8");
    }

    // en_US or en_GB, then .UTF-8 or .utf8: the two English locales whose answers EnglishCharacterRanges holds
    private static bool IsEnglishUtf8(string name)
    {
        return name.Length > 5
            && IsOneOf(name: name[..5], first: "en_US", second: "en_GB")
            && IsOneOf(name: name[5..], first: ".UTF-8", second: ".utf8");
    }

    private static bool IsOneOf(string name, string first, string second)
    {
        return StringComparer.Ordinal.Equals(x: name, y: first) || StringComparer.Ordinal.Equals(x: name, y: second);
    }
}
