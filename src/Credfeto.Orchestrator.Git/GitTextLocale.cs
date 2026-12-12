namespace Credfeto.Orchestrator.Git;

// How bash's [[ =~ ]] (glibc's regex) reads a branch name or stash subject in the caller's locale
public enum GitTextLocale
{
    // C or POSIX: every byte is a character, and only ASCII letters and digits are in [A-Za-z] and [0-9]
    BYTES,

    // A UTF-8 LC_CTYPE with C or C.UTF-8 collation: UTF-8 characters as glibc decodes them (GlibcUtf8), a byte that
    // does not start one is a character no bracket takes, and [A-Za-z] and [0-9] are ASCII only
    UTF8,

    // A UTF-8 LC_CTYPE with en_US.UTF-8 or en_GB.UTF-8 collation: as UTF8, but [A-Za-z] and [0-9] also take the
    // non-ASCII characters in EnglishCharacterRanges
    UTF8_ENGLISH,
}
