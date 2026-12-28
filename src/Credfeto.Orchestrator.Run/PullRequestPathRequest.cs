using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// What oneshot sends for a pull request's path (slice 127 of 128 of #252, PullRequestPath), every value as bash had it,
// each NUL-ended, in this order: the mode (direct for a pull request from the work queue, pivot for an Issue whose
// repository has an open pull request the bot is driving), the item's number (the pull request's, or the Issue's on
// the pivot), main's item_repo, REPO_FULL, OWNER, SESSION_BASE_DIR, ORCHESTRATOR_STATE_DIR, ORCHESTRATOR_CMD,
// ORCHESTRATOR_CFWF_MCP_URL, _GH_ME (empty for none), main's item_priority, GH_ITEM_FETCH_RETRY_ATTEMPTS and
// GH_ITEM_FETCH_RETRY_DELAY_SECS, GH_USER_RETRY_ATTEMPTS and GH_USER_RETRY_DELAY_SECS, FINGERPRINT_SCHEMA_VERSION,
// CI_CHECK_TIMEOUT_MINUTES, UNKNOWN_MERGE_STATE_TIMEOUT_MINUTES, MAX_PR_IDLE_INVOCATIONS, MAX_PR_TOTAL_INVOCATIONS,
// MAX_ISSUE_IDLE_INVOCATIONS, MAX_ISSUE_TOTAL_INVOCATIONS, MAX_PR_ENV_AUTO_UNBLOCKS, ORCHESTRATOR_IMAGE, the work-item,
// blocked pull-request and awaiting-approval webhook lists as _discord_webhook_for resolves them, the values
// _load_invocation_counts hands the tool as --ctype and --collate, the board caches (_WF_PROJECT_ID,
// _WF_ITEM_STATUS_FETCHED of REPO_FULL, REPO_FULL's entries of _WF_ITEM_STATUS_OPTION_ID and of _WF_ITEM_BOARD_PRESENCE
// as key and value pairs, each joined by a unit separator and ended by a record separator, and _WF_OPTION_IDS: its
// count and its name and id pairs the same way), the repository's cached auto-merge setting, MAX_SIMPLIFY_ITERATIONS,
// MAX_CODE_REVIEW_ITERATIONS, MAX_SECURITY_REVIEW_ITERATIONS, MAX_COVERAGE_ITERATIONS, REPO_WORK_DIR,
// WHITELISTED_USERS, TRUSTED_APPS, PR_CREATOR_LOGIN, GH_COLLABORATORS_RETRY_ATTEMPTS and
// GH_COLLABORATORS_RETRY_DELAY_SECS, GIT_USER_EMAIL, the trusted logins cached for the repository
// (_TRUSTED_LOGINS_JSON, empty for none) and, for the pivot, whether the Issue's plan is approved on the board (true or
// false, as issue_plan_approved prints it)
[DebuggerDisplay("Number={NumberText} Pivot={Pivot}")]
public sealed class PullRequestPathRequest
{
    // How many NUL-ended values oneshot sends
    public const int FieldCount = 49;

    private const string DIRECT = "direct";

    private const string PIVOT = "pivot";

    private readonly IReadOnlyList<byte[]> _values;

    private PullRequestPathRequest(IReadOnlyList<byte[]> values, bool pivot)
    {
        this._values = values;
        this.Pivot = pivot;
    }

    public bool Pivot { get; }

    public ReadOnlyMemory<byte> Number => this._values[1];

    public string NumberText => Encoding.UTF8.GetString(this._values[1]);

    public ReadOnlyMemory<byte> Repository => this._values[2];

    public ReadOnlyMemory<byte> RepositoryFull => this._values[3];

    public ReadOnlyMemory<byte> Owner => this._values[4];

    public ReadOnlyMemory<byte> SessionDirectory => this._values[5];

    public ReadOnlyMemory<byte> StateDirectory => this._values[6];

    public ReadOnlyMemory<byte> Command => this._values[7];

    public ReadOnlyMemory<byte> McpUrl => this._values[8];

    public ReadOnlyMemory<byte> Login => this._values[9];

    public ReadOnlyMemory<byte> Priority => this._values[10];

    public ReadOnlyMemory<byte> FetchAttempts => this._values[11];

    public ReadOnlyMemory<byte> FetchDelay => this._values[12];

    public ReadOnlyMemory<byte> UserAttempts => this._values[13];

    public ReadOnlyMemory<byte> UserDelay => this._values[14];

    public ReadOnlyMemory<byte> SchemaVersion => this._values[15];

    public ReadOnlyMemory<byte> CiTimeoutMinutes => this._values[16];

    public ReadOnlyMemory<byte> UnknownMergeStateMinutes => this._values[17];

    public ReadOnlyMemory<byte> MaxPullRequestIdle => this._values[18];

    public ReadOnlyMemory<byte> MaxPullRequestTotal => this._values[19];

    public ReadOnlyMemory<byte> MaxIssueIdle => this._values[20];

    public ReadOnlyMemory<byte> MaxIssueTotal => this._values[21];

    public ReadOnlyMemory<byte> MaxEnvUnblocks => this._values[22];

    public ReadOnlyMemory<byte> Image => this._values[23];

    public ReadOnlyMemory<byte> WorkItemWebhooks => this._values[24];

    public ReadOnlyMemory<byte> BlockedWebhooks => this._values[25];

    public ReadOnlyMemory<byte> ApprovalWebhooks => this._values[26];

    public ReadOnlyMemory<byte> CharacterType => this._values[27];

    public ReadOnlyMemory<byte> Collation => this._values[28];

    public ReadOnlyMemory<byte> ProjectId => this._values[29];

    public ReadOnlyMemory<byte> Fetched => this._values[30];

    public ReadOnlyMemory<byte> CachedOptionIds => this._values[31];

    public ReadOnlyMemory<byte> CachedPresences => this._values[32];

    public ReadOnlyMemory<byte> OptionCount => this._values[33];

    public ReadOnlyMemory<byte> Options => this._values[34];

    public ReadOnlyMemory<byte> AutoMergeAllowed => this._values[35];

    public ReadOnlyMemory<byte> SimplifyCap => this._values[36];

    public ReadOnlyMemory<byte> ReviewCap => this._values[37];

    public ReadOnlyMemory<byte> SecurityCap => this._values[38];

    public ReadOnlyMemory<byte> CoverageCap => this._values[39];

    public ReadOnlyMemory<byte> WorkDirectory => this._values[40];

    public ReadOnlyMemory<byte> Whitelist => this._values[41];

    public ReadOnlyMemory<byte> Apps => this._values[42];

    public ReadOnlyMemory<byte> Creator => this._values[43];

    public ReadOnlyMemory<byte> CollaboratorAttempts => this._values[44];

    public ReadOnlyMemory<byte> CollaboratorDelay => this._values[45];

    public ReadOnlyMemory<byte> Email => this._values[46];

    public ReadOnlyMemory<byte> CachedTrustedLogins => this._values[47];

    public bool PlanApproved => this._values[48].AsSpan().SequenceEqual("true"u8);

    // The request in the values oneshot sent, or null when there are not exactly FieldCount, the mode is not one, the
    // number is not one or the plan answer is neither true nor false
    public static PullRequestPathRequest? Read(IReadOnlyList<byte[]> fields)
    {
        if (fields.Count != FieldCount || !IsNumber(fields[1]))
        {
            return null;
        }

        string mode = Encoding.ASCII.GetString(fields[0]);
        bool pivot = StringComparer.Ordinal.Equals(x: mode, y: PIVOT);
        bool known = pivot || StringComparer.Ordinal.Equals(x: mode, y: DIRECT);
        bool planAnswer = fields[48].AsSpan().SequenceEqual("true"u8) || fields[48].AsSpan().SequenceEqual("false"u8);

        return known && planAnswer ? new(values: fields, pivot: pivot) : null;
    }

    // The same request for another number (the pull request oneshot's pivot found for its Issue)
    public PullRequestPathRequest For(ReadOnlySpan<byte> number)
    {
        List<byte[]> values = [.. this._values];
        values[1] = number.ToArray();

        return new(values: values, pivot: this.Pivot);
    }

    // The value a key has in one of the cached maps (key, unit separator, value, record separator), empty for none
    public static byte[] Cached(ReadOnlySpan<byte> map, ReadOnlySpan<byte> key)
    {
        while (!map.IsEmpty)
        {
            int end = map.IndexOf((byte)0x1e);
            ReadOnlySpan<byte> entry = end < 0 ? map : map[..end];
            int unit = entry.IndexOf((byte)0x1f);

            if (unit >= 0 && entry[..unit].SequenceEqual(key))
            {
                return entry[(unit + 1)..].ToArray();
            }

            map = end < 0 ? [] : map[(end + 1)..];
        }

        return [];
    }

    // 1 to 9 ASCII digits
    private static bool IsNumber(byte[] value)
    {
        return value.Length is > 0 and < 10
            && !value.AsSpan().ContainsAnyExceptInRange(lowInclusive: (byte)'0', highInclusive: (byte)'9');
    }
}
