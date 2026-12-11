namespace Credfeto.Orchestrator.Git;

public enum StaleBranchMatch
{
    NO_MATCH,
    MATCH,

    // Bash decides it by the locale: a non-ASCII character where the regex is still looking (IssueBranchPattern.Match,
    // when the tool is not told the locale)
    LOCALE_DEPENDENT,
}
