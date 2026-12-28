using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The answer oneshot reads (slice 127 of 128 of #252), each value NUL-ended: "session", the verdict (completed, died
// or infra), whether the agent image has been pulled this run and the agent container's memory limit (lib/globals'
// per-run values, handed back), the infra-failure kind (counted, blocked, unreadable or preflight), the status-log
// reason and the Blocked reason, 1 for a likely GitHub outage, die's message, the notice die's caller sends first (its
// kind, text and extra value: the resume time of a rate limit, the host-health key), 1 to report an unparseable rate
// limit, the permission-denials notice (summary and count), the slow-pull notice (duration and baseline) and the
// session-stalled notice (1, the denial count, the denied commands and the result text). The notices are lib/discord's,
// sent by oneshot, which holds the webhook URLs; before the container starts the file holds "session" and "started"
public sealed class SessionAnswer
{
    public const string Completed = "completed";

    public const string Died = "died";

    public const string Infra = "infra";

    public const string Started = "started";

    // The infra-failure kinds
    public const string Counted = "counted";

    public const string Blocked = "blocked";

    public const string Unreadable = "unreadable";

    public const string Preflight = "preflight";

    // How many values a whole answer holds
    public const int FieldCount = 21;

    public string Verdict { get; set; } = Completed;

    public bool ImagePulled { get; set; }

    public string Memory { get; set; } = string.Empty;

    public string InfraKind { get; set; } = string.Empty;

    public string StatusReason { get; set; } = string.Empty;

    public string BlockedReason { get; set; } = string.Empty;

    public bool Outage { get; set; }

    public string DieMessage { get; set; } = string.Empty;

    public string NoticeKind { get; set; } = string.Empty;

    public string NoticeText { get; set; } = string.Empty;

    public string NoticeExtra { get; set; } = string.Empty;

    public bool ReportUnparseable { get; set; }

    public string DenialsSummary { get; set; } = string.Empty;

    public string DenialsCount { get; set; } = string.Empty;

    public string PullDuration { get; set; } = string.Empty;

    public string PullBaseline { get; set; } = string.Empty;

    public bool Stalled { get; set; }

    public string StalledCount { get; set; } = string.Empty;

    public string StalledCommands { get; set; } = string.Empty;

    public string StalledText { get; set; } = string.Empty;

    // What the file holds just before the container starts
    public static byte[] StartedBytes { get; } = Encoding.UTF8.GetBytes("session\0" + Started + "\0");

    public byte[] Bytes()
    {
        IReadOnlyList<string> values =
        [
            "session",
            this.Verdict,
            Bit(this.ImagePulled),
            this.Memory,
            this.InfraKind,
            this.StatusReason,
            this.BlockedReason,
            Bit(this.Outage),
            this.DieMessage,
            this.NoticeKind,
            this.NoticeText,
            this.NoticeExtra,
            Bit(this.ReportUnparseable),
            this.DenialsSummary,
            this.DenialsCount,
            this.PullDuration,
            this.PullBaseline,
            Bit(this.Stalled),
            this.StalledCount,
            this.StalledCommands,
            this.StalledText,
        ];
        StringBuilder answer = new();

        foreach (string value in values)
        {
            answer.Append(value).Append('\0');
        }

        return Encoding.UTF8.GetBytes(answer.ToString());
    }

    private static string Bit(bool value)
    {
        return value ? "1" : "0";
    }
}
