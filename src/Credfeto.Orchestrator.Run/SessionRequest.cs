using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// What oneshot sends run session (slice 127 of 128 of #252): each of main's locals and lib's globals the session and
// the steps after it read, as NUL-ended NAME=value pairs (the big texts, the prompt and the JSON among them, and the
// three tokens, which never reach an argument list); every name in Names exactly once
[DebuggerDisplay("{ItemType} {ItemId}")]
public sealed class SessionRequest
{
    // The names oneshot sends, each once
    public static readonly IReadOnlyList<string> Names =
    [
        "ITEM_TYPE",
        "ITEM_ID",
        "ITEM_REPO",
        "REPO_FULL",
        "OWNER",
        "ORCHESTRATOR_CMD",
        "CTYPE",
        "COLLATE",
        "REPO_WORK_DIR",
        "RULES_DIR",
        "SESSION_BASE_DIR",
        "CLAUDE_STATE_DIR",
        "ORCHESTRATOR_CACHE_DIR",
        "ORCHESTRATOR_STATE_DIR",
        "XDG_RUNTIME_DIR",
        "HOME",
        "SECRET_FILES_DIR",
        "SECRET_FILES_LOCAL_DIR",
        "SECRET_FILES_NEVER_SECRET",
        "CONTAINER_REPO_PATH",
        "CONTAINER_RULES_PATH",
        "CONTAINER_SCRATCH_PATH",
        "PRECHECK_CONTAINER_LOG",
        "PRECHECK_SESSION_LOG",
        "ORCHESTRATOR_IMAGE",
        "ORCHESTRATOR_IMAGE_PULLED_THIS_RUN",
        "AGENT_TIMEOUT_SECS",
        "AGENT_TIMEOUT_MINUTES",
        "AGENT_CONTAINER_KILL_AFTER",
        "PODMAN_CGROUP_PARENT",
        "SSH_AUTH_SOCK",
        "AGENT_CONTAINER_MEMORY",
        "ORCHESTRATOR_CONTAINER_MEMORY",
        "ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB",
        "CONTAINER_MEMORY_RESERVE_DEFAULT_MB",
        "CONTAINER_MEMORY_RESERVE_PERCENT",
        "CONTAINER_MEMORY_FLOOR_MB",
        "CONTAINER_MEMORY_FALLBACK",
        "HOST_MEMINFO_PATH",
        "GIT_SIGNING_KEY",
        "GIT_USER_NAME",
        "GIT_USER_EMAIL",
        "GH_HOST",
        "CLAUDE_CODE_AUTO_COMPACT_WINDOW",
        "CODEGRAPH_INIT_TIMEOUT_SECS",
        "OWNER_TOKEN",
        "GH_ENTERPRISE_TOKEN",
        "KB_MCP_TOKEN",
        "PROMPT",
        "CLAUDE_MD",
        "MAX_PROMPT_CHARS",
        "TRANSCRIPT_ITEM_RETENTION_DAYS",
        "PULL_DURATION_HISTORY_SIZE",
        "PULL_DURATION_THRESHOLD_MULTIPLIER",
        "PULL_DURATION_MIN_SAMPLES",
        "PREFLIGHT_GITHUB_SSH_AUTH_TEXT",
        "TOOL_DENIAL_MENTION",
        "TOOL_DENIED_GIVE_UP",
        "TOOL_DENIED_WORKAROUND",
        "TOOL_DENIED_NEGATED",
        "CLEAN_REVIEW",
        "REVIEW_FINDINGS",
        "REVIEW_FINDINGS_NEGATED",
        "REVIEW_RESULT_CLEAN_MARKER",
        "REVIEW_RESULT_FINDINGS_MARKER",
        "RATE_LIMIT_RESUME_BUFFER_SECS",
        "MAX_CONSECUTIVE_INFRA_FAILURES",
        "PREFLIGHT_FAILURES_BEFORE_SKIP",
        "ITEM_HEAD_SHA",
        "CHECKOUT_BRANCH",
        "PR_IDLE_ADVANCE",
        "PR_INVOCATION_TOTAL",
        "PR_INVOCATION_IDLE",
        "MAX_PR_IDLE_INVOCATIONS",
        "PR_JSON",
        "TRUSTED_LOGINS",
        "TRUSTED_USERS",
        "FINGERPRINT_TRUSTED",
        "PR_REVIEW_COMMENTS",
        "PR_ISSUE_COMMENTS",
        "GH_ME",
        "PR_REQUIRED_CHECKS",
        "PR_BASE_REQUIRES_CHECKS",
        "PR_HEAD_SHA",
        "PR_CREATOR_LOGIN",
        "GH_ITEM_FETCH_RETRY_ATTEMPTS",
        "GH_ITEM_FETCH_RETRY_DELAY_SECS",
        "CFWF_MCP_URL",
        "WF_PROJECT_ID",
        "WF_STATUS_FIELD_ID",
        "WF_OPTION_IDS",
        "ORIGINAL_ISSUE_ID",
        "PLAN_APPROVED",
        "ISSUE_IDLE_ADVANCE",
        "ISSUE_INVOCATION_TOTAL",
        "ISSUE_INVOCATION_IDLE",
        "FINGERPRINT_SCHEMA_VERSION",
    ];

    // The values that must be whole numbers
    private static readonly string[] Numbers =
    [
        "AGENT_TIMEOUT_SECS",
        "AGENT_TIMEOUT_MINUTES",
        "CONTAINER_MEMORY_RESERVE_DEFAULT_MB",
        "CONTAINER_MEMORY_RESERVE_PERCENT",
        "CONTAINER_MEMORY_FLOOR_MB",
        "MAX_PROMPT_CHARS",
        "TRANSCRIPT_ITEM_RETENTION_DAYS",
        "PULL_DURATION_HISTORY_SIZE",
        "PULL_DURATION_THRESHOLD_MULTIPLIER",
        "PULL_DURATION_MIN_SAMPLES",
        "RATE_LIMIT_RESUME_BUFFER_SECS",
        "MAX_CONSECUTIVE_INFRA_FAILURES",
        "PREFLIGHT_FAILURES_BEFORE_SKIP",
        "PR_INVOCATION_TOTAL",
        "PR_INVOCATION_IDLE",
        "MAX_PR_IDLE_INVOCATIONS",
        "GH_ITEM_FETCH_RETRY_ATTEMPTS",
        "GH_ITEM_FETCH_RETRY_DELAY_SECS",
        "ISSUE_INVOCATION_TOTAL",
        "ISSUE_INVOCATION_IDLE",
        "FINGERPRINT_SCHEMA_VERSION",
    ];

    private readonly IReadOnlyDictionary<string, string> _values;

    private SessionRequest(IReadOnlyDictionary<string, string> values)
    {
        this._values = values;
    }

    public string ItemType => this.Text("ITEM_TYPE");

    public string ItemId => this.Text("ITEM_ID");

    public string ItemRepo => this.Text("ITEM_REPO");

    public string RepoFull => this.Text("REPO_FULL");

    public string Owner => this.Text("OWNER");

    public string Command => this.Text("ORCHESTRATOR_CMD");

    public bool IsPullRequest => StringComparer.Ordinal.Equals(x: this.ItemType, y: "PullRequest");

    public bool IsIssue => StringComparer.Ordinal.Equals(x: this.ItemType, y: "Issue");

    // "<type> #<id> in <repository>", as main's messages name the item
    public string Item => this.ItemType + " #" + this.ItemId + " in " + this.ItemRepo;

    // The value sent for name (one of Names)
    public string Text(string name)
    {
        return this._values[name];
    }

    // A value Read checked is a whole number
    public int Number(string name)
    {
        return int.Parse(s: this._values[name], style: NumberStyles.None, provider: CultureInfo.InvariantCulture);
    }

    // Whether a flag is exactly "1", as main's [ "${x}" = "1" ] tests
    public bool Flag(string name)
    {
        return StringComparer.Ordinal.Equals(x: this._values[name], y: "1");
    }

    // The request in the values oneshot sent, or null when a value is not NAME=value, a name is not one of Names or
    // comes twice, a name is missing, or a number is not plain digits
    public static SessionRequest? Read(IReadOnlyList<byte[]> fields)
    {
        Dictionary<string, string> values = [with(StringComparer.Ordinal)];

        foreach (byte[] field in fields)
        {
            string text = Encoding.UTF8.GetString(field);
            int equals = text.IndexOf('=', StringComparison.Ordinal);

            if (equals <= 0)
            {
                return null;
            }

            string name = text[..equals];

            if (!Known(name) || !values.TryAdd(key: name, value: text[(equals + 1)..]))
            {
                return null;
            }
        }

        return values.Count == Names.Count && Array.TrueForAll(array: Numbers, match: name => IsNumber(values[name]))
            ? new(values)
            : null;
    }

    // The request for these values (tests)
    public static SessionRequest? Of(IReadOnlyDictionary<string, string> values)
    {
        List<byte[]> fields = [];

        foreach ((string name, string value) in values)
        {
            fields.Add(Encoding.UTF8.GetBytes(name + "=" + value));
        }

        return Read(fields);
    }

    private static bool Known(string name)
    {
        return Names.Contains(value: name, comparer: StringComparer.Ordinal);
    }

    private static bool IsNumber(string value)
    {
        return value.Length is > 0 and < 10
            && value.AsSpan().IndexOfAnyExceptInRange(lowInclusive: '0', highInclusive: '9') < 0;
    }
}
