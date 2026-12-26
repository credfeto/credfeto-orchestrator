namespace Credfeto.Orchestrator.Run;

// Where read_pr_fields' values are among the tool's fields the run's read kept (slice 124 of ~128 of #252,
// PullRequestOpenRead.Fields): pr_field's names first, then Blocked, then _PR_FIELDS_MERGE (auto-merge unset, review
// gated, base branch) and _PR_FIELDS_ROUTING (changes requested, review required, dirty or behind, placeholder file)
internal static class RestFields
{
    public const int STATE = 0;

    public const int DRAFT = 1;

    public const int MERGE_STATE = 2;

    public const int HEAD_BRANCH = 3;

    public const int TITLE = 4;

    public const int HEAD_SHA = 5;

    public const int CROSS_REPOSITORY = 6;

    public const int COMMENTS = 7;

    public const int MERGE = 11;

    public const int ROUTING = 14;

    // _PR_FIELDS_MERGE's
    public const int AUTO_MERGE_UNSET = 0;

    public const int REVIEW_GATED = 1;

    public const int BASE_BRANCH = 2;

    // _PR_FIELDS_ROUTING's
    public const int CHANGES_REQUESTED = 0;

    public const int REVIEW_REQUIRED = 1;

    public const int DIRTY_OR_BEHIND = 2;

    public const int PLACEHOLDER = 3;
}
