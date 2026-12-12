namespace Credfeto.Orchestrator.Podman;

// How bash reads a message in the locale it runs in, from the effective LC_CTYPE and LC_COLLATE names lib/podman
// passes (${LC_ALL:-${LC_CTYPE:-${LANG:-}}} and the same for LC_COLLATE: a shell variable need not be exported, so
// the tool's own environment is not used). LC_CTYPE decides how bytes make characters and how case maps; LC_COLLATE
// decides only what a bracket range such as [a-z] takes. Probed with bash 5.3 / glibc 2.44 (SessionTextLocales).
public enum SessionTextLocale
{
    // LC_CTYPE C or POSIX (or unset), with any collation the tool knows: every byte is one character, and 0x80 to
    // 0xFF are no letter, digit or space and are not case-mapped (an English collation changes nothing here)
    BYTES,

    // A UTF-8 LC_CTYPE (C.UTF-8, en_US or en_GB) with C or C.UTF-8 collation: characters as glibc decodes them
    // (GlibcUtf8), case as glibc maps it (GlibcCaseMapping), and ranges by code point
    UTF8,

    // A UTF-8 LC_CTYPE with en_US.UTF-8 or en_GB.UTF-8 collation: as UTF8, but [a-z], [0-9] and [1-9] also take the
    // non-ASCII characters in EnglishBracketRanges and EnglishCharacterRanges
    UTF8_ENGLISH,

    // Another en_XX UTF-8 locale for either category: only ASCII text is answered (bash gives it the same answers as
    // in C), anything else is refused
    ASCII,
}
