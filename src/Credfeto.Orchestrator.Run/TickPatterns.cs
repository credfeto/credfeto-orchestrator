namespace Credfeto.Orchestrator.Run;

// lib/globals' pattern lists and patterns (slice 128 of 128 of #252), as bash held them
internal static class TickPatterns
{
    public static readonly string[] ToolDenialMention =
    [
        "Bash( tool| commands?| calls?)? (is|are|was|were|has been|have been|(is|are) being) (now |completely |"
            + "entirely |fully )?(denied|disabled|blocked)",
        "Bash( tool)? (is|was|has been) no longer (allowed|available|permitted)",
        "don[^a-z ]{1,3}t ask.{0,2} mode",
    ];

    public static readonly string[] ToolDeniedGiveUp =
    [
        "(cannot|can not|can[^a-z ]{1,3}t|couldn[^a-z ]{1,3}t|could not|unable to) (continue|proceed)",
        "(cannot|can not|can[^a-z ]{1,3}t|couldn[^a-z ]{1,3}t|could not|unable to) make any progress|" + "no progress",
        "stopping here|have stopped|stopped (work|the session)|stopped before (doing|starting|any)|giving up|"
            + "gave up",
        "(a |the )?(permission )?denial stopped me|stopped me from",
        "nothing( below| else)? (has been|was) done|(couldn[^a-z ]{1,3}t|could not) do anything",
        "re-?invoke me|to continue, (either )?allow",
        "rest of (the|this) session|(partway|part way|halfway) through (the|this) session|(denied|disabled|"
            + "blocked) (in|for) (the|this) session",
        "Bash( tool)? (is|was|has been) (now (denied|disabled)|no longer (allowed|available|permitted))",
    ];

    public static readonly string[] ToolDeniedWorkaround =
    [
        "(^|[^a-z])(instead|finished|completed|pushed|succeeded)([^a-z]|$)",
        "worked (round|around)|(is|are|was|were) complete([^a-z]|$)",
    ];

    public static readonly string[] ToolDeniedNegatedWorkaround =
    [
        "([a-z]n[^a-z ]{1,3}t|(^|[^a-z])(not|never|no|cannot))( yet)?( be| been)? (finished|completed|pushed|"
            + "succeeded)",
        "(^|[^a-z])(nothing|no)( [a-z]+){0,3} (was|were|has been|have been|is|are) (finished|completed|pushed|"
            + "succeeded)",
    ];

    public static readonly string[] CleanReview =
    [
        "review: no (high-confidence )?(findings|vulnerabilities|issues)",
        "(found|identified|there (are|were)) no (high-confidence |exploitable |new |"
            + "real )*(security )?(vulnerabilities|findings|issues)",
        "(^|[^a-z])no (high-confidence |exploitable |new |real )*(security )?(vulnerabilities|findings|"
            + "issues) (were |was )?(found|identified|reported)",
        "(code|security) review[^.]{0,40} (found nothing|is clean|was clean|came back clean)",
        "(^|[^a-z])no findings([^a-z]|$)",
    ];

    public static readonly string[] ReviewFindings =
    [
        "(^|[^a-z])([1-9][0-9]*|one|two|three|four|five|several|multiple|some) (new |real |valid |"
            + "high-confidence |medium-confidence |low-confidence )*(findings?|vulnerabilit(y|ies)|issues?)([^a-z]|$)",
        "(^|[^a-z])(fixed|pushed|committed)([^a-z]|$)",
        "not converging|round cap|blocked label|add(ed)? (the )?blocked",
        "(findings?|vulnerabilit(y|ies)|issues?) (remains?|is unresolved|are unresolved|still open)",
    ];

    public static readonly string[] ReviewFindingsNegated =
    [
        "([a-z]n[^a-z ]{1,3}t|(^|[^a-z])(not|never|no|nothing))( [a-z]+){0,3} (fixed|pushed|committed)",
    ];

    public const string ApprovalLineKeyword = "(^|[^A-Za-z0-9_])(approved|lgtm)([^A-Za-z0-9_]|$)";

    public const string ApprovalNegation =
        "(^|[^A-Za-z])(not|no|never|nope|cannot|pending|awaiting|until|unless|once|if|yet|almost|nearly|"
        + "partially)([^A-Za-z]|$)|(do|does|did|is|are|was|were|has|have|had|ca|wo|could|would|should|must|need|"
        + "ai)n.?t([^A-Za-z]|$)|[?]";
}
