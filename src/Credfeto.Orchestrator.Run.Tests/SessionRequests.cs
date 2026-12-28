using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run.Tests;

// A session request as oneshot sends it for Issue #7 in acme/r1 (slice 127 of 128 of #252), each value a test changes
// given over the defaults
internal static class SessionRequests
{
    public const string TOKEN = "oauth-token-value-never-logged";

    public const string PULL_REQUEST_JSON = "{\"number\":9,\"assignees\":[]}";

    private static readonly Dictionary<string, string> Defaults = new(StringComparer.Ordinal)
    {
        ["ITEM_TYPE"] = "Issue",
        ["ITEM_ID"] = "7",
        ["ITEM_REPO"] = "acme/r1",
        ["REPO_FULL"] = "acme/r1",
        ["OWNER"] = "acme",
        ["ORCHESTRATOR_CMD"] = "/opt/tool",
        ["CTYPE"] = "C.UTF-8",
        ["COLLATE"] = "C.UTF-8",
        ["REPO_WORK_DIR"] = "/work/r1",
        ["RULES_DIR"] = "/rules",
        ["SESSION_BASE_DIR"] = "/state/sessions",
        ["CLAUDE_STATE_DIR"] = "/state/claude",
        ["ORCHESTRATOR_CACHE_DIR"] = "/cache",
        ["ORCHESTRATOR_STATE_DIR"] = "/state",
        ["XDG_RUNTIME_DIR"] = "/run/user",
        ["HOME"] = "/home/me",
        ["SECRET_FILES_DIR"] = "/secrets",
        ["SECRET_FILES_LOCAL_DIR"] = "/secrets-local",
        ["SECRET_FILES_NEVER_SECRET"] = ".env.example",
        ["CONTAINER_REPO_PATH"] = "/workspace",
        ["CONTAINER_RULES_PATH"] = "/rules-in",
        ["CONTAINER_SCRATCH_PATH"] = "/scratch",
        ["PRECHECK_CONTAINER_LOG"] = "/scratch/pre-commit-check.log",
        ["PRECHECK_SESSION_LOG"] = string.Empty,
        ["ORCHESTRATOR_IMAGE"] = "registry.example/agent:latest",
        ["ORCHESTRATOR_IMAGE_PULLED_THIS_RUN"] = "1",
        ["AGENT_TIMEOUT_SECS"] = "5400",
        ["AGENT_TIMEOUT_MINUTES"] = "90",
        ["AGENT_CONTAINER_KILL_AFTER"] = "60s",
        ["PODMAN_CGROUP_PARENT"] = string.Empty,
        ["SSH_AUTH_SOCK"] = string.Empty,
        ["AGENT_CONTAINER_MEMORY"] = "8g",
        ["ORCHESTRATOR_CONTAINER_MEMORY"] = string.Empty,
        ["ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB"] = string.Empty,
        ["CONTAINER_MEMORY_RESERVE_DEFAULT_MB"] = "1536",
        ["CONTAINER_MEMORY_RESERVE_PERCENT"] = "10",
        ["CONTAINER_MEMORY_FLOOR_MB"] = "2048",
        ["CONTAINER_MEMORY_FALLBACK"] = "8g",
        ["HOST_MEMINFO_PATH"] = "/proc/meminfo",
        ["GIT_SIGNING_KEY"] = string.Empty,
        ["GIT_USER_NAME"] = "Bot",
        ["GIT_USER_EMAIL"] = "bot@example.com",
        ["GH_HOST"] = string.Empty,
        ["CLAUDE_CODE_AUTO_COMPACT_WINDOW"] = "200000",
        ["CODEGRAPH_INIT_TIMEOUT_SECS"] = "120",
        ["OWNER_TOKEN"] = TOKEN,
        ["GH_ENTERPRISE_TOKEN"] = string.Empty,
        ["KB_MCP_TOKEN"] = string.Empty,
        ["PROMPT"] = "Do the work",
        ["CLAUDE_MD"] = "# Rules",
        ["MAX_PROMPT_CHARS"] = "100000",
        ["TRANSCRIPT_ITEM_RETENTION_DAYS"] = "14",
        ["PULL_DURATION_HISTORY_SIZE"] = "10",
        ["PULL_DURATION_THRESHOLD_MULTIPLIER"] = "3",
        ["PULL_DURATION_MIN_SAMPLES"] = "5",
        ["PREFLIGHT_GITHUB_SSH_AUTH_TEXT"] = "SSH key is not authorized to access GitHub",
        ["TOOL_DENIAL_MENTION"] = "denied",
        ["TOOL_DENIED_GIVE_UP"] = "give up",
        ["TOOL_DENIED_WORKAROUND"] = "instead",
        ["TOOL_DENIED_NEGATED"] = "no workaround",
        ["CLEAN_REVIEW"] = "no findings",
        ["REVIEW_FINDINGS"] = "fixed",
        ["REVIEW_FINDINGS_NEGATED"] = "nothing fixed",
        ["REVIEW_RESULT_CLEAN_MARKER"] = "REVIEW-RESULT: CLEAN",
        ["REVIEW_RESULT_FINDINGS_MARKER"] = "REVIEW-RESULT: FINDINGS",
        ["RATE_LIMIT_RESUME_BUFFER_SECS"] = "3600",
        ["MAX_CONSECUTIVE_INFRA_FAILURES"] = "5",
        ["PREFLIGHT_FAILURES_BEFORE_SKIP"] = "2",
        ["ITEM_HEAD_SHA"] = "abc123",
        ["CHECKOUT_BRANCH"] = "issue-7",
        ["PR_IDLE_ADVANCE"] = "0",
        ["PR_INVOCATION_TOTAL"] = "3",
        ["PR_INVOCATION_IDLE"] = "1",
        ["MAX_PR_IDLE_INVOCATIONS"] = "5",
        ["PR_JSON"] = string.Empty,
        ["TRUSTED_LOGINS"] = "[\"owner\"]",
        ["TRUSTED_USERS"] = "[\"owner\"]",
        ["FINGERPRINT_TRUSTED"] = "[\"owner\"]",
        ["PR_REVIEW_COMMENTS"] = "[]",
        ["PR_ISSUE_COMMENTS"] = "[]",
        ["GH_ME"] = "bot",
        ["PR_REQUIRED_CHECKS"] = string.Empty,
        ["PR_BASE_REQUIRES_CHECKS"] = "false",
        ["PR_HEAD_SHA"] = string.Empty,
        ["PR_CREATOR_LOGIN"] = "prpixie",
        ["GH_ITEM_FETCH_RETRY_ATTEMPTS"] = "2",
        ["GH_ITEM_FETCH_RETRY_DELAY_SECS"] = "0",
        ["CFWF_MCP_URL"] = "https://mcp.example/mcp",
        ["WF_PROJECT_ID"] = string.Empty,
        ["WF_STATUS_FIELD_ID"] = string.Empty,
        ["WF_OPTION_IDS"] = string.Empty,
        ["ORIGINAL_ISSUE_ID"] = string.Empty,
        ["PLAN_APPROVED"] = "false",
        ["ISSUE_IDLE_ADVANCE"] = "0",
        ["ISSUE_INVOCATION_TOTAL"] = "2",
        ["ISSUE_INVOCATION_IDLE"] = "0",
        ["FINGERPRINT_SCHEMA_VERSION"] = "2",
    };

    public static Dictionary<string, string> Values(params (string Name, string Value)[] changes)
    {
        Dictionary<string, string> values = new(Defaults, StringComparer.Ordinal);

        foreach ((string name, string value) in changes)
        {
            values[name] = value;
        }

        return values;
    }

    public static SessionRequest Issue(params (string Name, string Value)[] changes)
    {
        return SessionRequest.Of(Values(changes)) ?? throw new InvalidOperationException("not a request");
    }

    public static SessionRequest PullRequest(params (string Name, string Value)[] changes)
    {
        List<(string Name, string Value)> all =
        [
            ("ITEM_TYPE", "PullRequest"),
            ("ITEM_ID", "9"),
            ("PR_JSON", PULL_REQUEST_JSON),
            ("PR_HEAD_SHA", "head1"),
            .. changes,
        ];

        return Issue([.. all]);
    }

    // The 21 NUL-ended fields discovery pr-fields-for prints, the head commit and the assignee answer set
    public static string PullRequestFields(string head, bool assignedToAnother)
    {
        string[] fields = new string[21];
        Array.Fill(array: fields, value: string.Empty);
        fields[5] = head;
        fields[8] = "false";
        fields[10] = "false";
        fields[20] = assignedToAnother ? "true" : "false";

        return string.Join(separator: '\0', value: fields) + "\0";
    }
}
