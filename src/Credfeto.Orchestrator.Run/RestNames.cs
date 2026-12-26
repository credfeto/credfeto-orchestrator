using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The names the rest of the pull-request path depends on (slice 124 of ~128 of #252, PullRequestRest): the variables
// main's loop and lib's functions on the path declare local or set (an environment holding one of them could reach a
// command differently from bash, whose export cache decides it), and the commands it runs by name besides bash's
// builtins and the tool (an exported function of one of those names is what bash runs in its place)
internal static class RestNames
{
    public static IReadOnlyList<string> Commands { get; } =
    [
        "awk",
        "cat",
        "curl",
        "date",
        "gh",
        "git",
        "grep",
        "jq",
        "mkdir",
        "mktemp",
        "rm",
        "sed",
        "sha256sum",
        "shasum",
        "sleep",
    ];

    // In ordinal order
    private static readonly string[] Locals =
    [
        "DISCORD_RESOLVED_WEBHOOK_URL",
        "PR_INVOCATION_IDLE",
        "PR_INVOCATION_TOTAL",
        "_PR_CI_GATE",
        "_REPO_AUTO_MERGE_ALLOWED",
        "_TRUSTED_LOGINS_JSON",
        "_WF_CONVERSION_FAILED",
        "_WF_ITEM_BOARD_PRESENCE",
        "_WF_ITEM_STATUS_FETCHED",
        "_WF_ITEM_STATUS_OPTION_ID",
        "allowed",
        "annotated",
        "answer",
        "answer_rc",
        "args",
        "armed",
        "attempt",
        "base",
        "base_branch",
        "base_requires_checks",
        "behind_by",
        "behind_rc",
        "board_status",
        "branch_name",
        "cap",
        "card",
        "checks_tool_output",
        "checks_tool_status",
        "cmd_rc",
        "color",
        "command",
        "comments_json",
        "comments_source",
        "count",
        "count_blocked",
        "count_error",
        "count_unchanged",
        "cov_content",
        "cov_summary",
        "current_time",
        "cursor",
        "cursor_args",
        "dedup_hash",
        "delivered",
        "diagnostic",
        "dotnet_logins",
        "elapsed",
        "entry_key",
        "entry_opt",
        "err",
        "exclude_login",
        "extra",
        "extra_file",
        "field",
        "fields",
        "file",
        "files",
        "fingerprint",
        "fingerprint_file",
        "gated_rc",
        "gh_noun",
        "has_next_page",
        "has_unaddressed_comment",
        "head",
        "head_args",
        "head_branch",
        "head_sha",
        "heading",
        "id",
        "idle",
        "idle_cap",
        "idle_var",
        "index",
        "input",
        "issue_comments_json",
        "item_id",
        "item_json",
        "item_priority",
        "item_repo",
        "item_status_log",
        "item_title",
        "item_type",
        "joined",
        "json",
        "key",
        "kind",
        "labels_json",
        "last_hash",
        "last_seen",
        "last_seen_timestamp",
        "last_sent",
        "latest",
        "line",
        "marker",
        "marker_and_cap",
        "marker_file",
        "max_len",
        "merge_state",
        "msg_type",
        "name",
        "next_cursor",
        "next_phase",
        "now",
        "oid",
        "opt_id",
        "option",
        "orchestrator_cmd_args",
        "outcome",
        "overall",
        "overall_text",
        "owner_slug",
        "page_json",
        "page_listing",
        "pattern",
        "payload",
        "position",
        "pr_advance_status",
        "pr_base_requires_checks",
        "pr_fp",
        "pr_has_unaddressed_comment",
        "pr_idle_advance",
        "pr_idle_status",
        "pr_is_draft",
        "pr_issue_comments",
        "pr_json",
        "pr_merge_state",
        "pr_next_phase",
        "pr_required_checks",
        "pr_required_checks_lookup_failed",
        "pr_review_comments",
        "presence",
        "priority",
        "priority_rank",
        "progress",
        "progress_state",
        "progress_text",
        "query",
        "rank",
        "rc",
        "read",
        "reason",
        "repo",
        "repo_full",
        "repo_name",
        "repo_owner",
        "required_checks_unknown",
        "required_names_json",
        "requires_checks",
        "response",
        "result",
        "review_comments_json",
        "review_pipeline_finished",
        "round_count",
        "saved_fp",
        "saved_timestamp",
        "skip_repos",
        "state_file",
        "state_tool_output",
        "state_tool_status",
        "status",
        "substatus",
        "suffix",
        "text",
        "timestamp",
        "title",
        "total",
        "total_cap",
        "total_var",
        "truncated",
        "truncated_reason",
        "trusted_file",
        "trusted_logins",
        "type",
        "url",
        "url_list",
        "urls",
        "value",
        "webhook_url",
    ];

    // Whether an environment entry is a variable one of the path's functions declares local or sets
    public static bool IsLocal(ReadOnlySpan<byte> entry)
    {
        int equals = entry.IndexOf((byte)'=');

        if (equals <= 0)
        {
            return false;
        }

        string name = Encoding.Latin1.GetString(entry[..equals]);

        return Array.BinarySearch(array: Locals, value: name, comparer: StringComparer.Ordinal) >= 0;
    }

    // Whether the environment holds none of the path's names and no function bash would run in place of one of its
    // commands, a builtin or the tool
    public static bool Clean(PullRequestRestRequest request)
    {
        ReadOnlyMemory<byte> command = request.Command;

        return request.Environment.All(entry =>
            !IsLocal(entry.Span)
            && !ExportedFunctions.IsShadowing(entry: entry.Span, command: command.Span, commands: Commands)
        );
    }
}
