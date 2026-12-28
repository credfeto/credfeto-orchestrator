using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// PullRequestPath's verdict for an item (slice 127 of 128 of #252): work (on to oneshot's Work block), skip (with the
// counter oneshot adds one to, empty for none, and the status-log entry it records for that item type and number, none
// when the status is empty), died (with the reason oneshot's die message names) or no-pr (the pivot found no pull
// request the bot is driving: oneshot goes on with the Issue). Serialise says the repository is marked as having active
// work; Notice is the item type of a Discord blocked notice oneshot sends after the answer (an Issue's), empty for
// none; Login is the GitHub login the path resolved and TrustedLogins the trusted logins it read, empty for none;
// OpenPullRequest and IssueJson are the pivot's pull request and Issue; PullRequestJson and Fields the pull request's
// read (its JSON and the fields the tool's discovery printed, as read_pr_fields took them), empty without one; Records
// what main's locals and caches hold once the rest of the path ran (PullRequestRest's records), null when it did not
[DebuggerDisplay("Verdict={Verdict} Counter={Counter} Status={Status}")]
public sealed record PullRequestPathDecision
{
    public const string Work = "work";

    public const string Skip = "skip";

    public const string Died = "died";

    public const string NoPullRequest = "no-pr";

    public string Verdict { get; init; } = Skip;

    public string Counter { get; init; } = string.Empty;

    public string LogType { get; init; } = "PullRequest";

    public string LogNumber { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public bool Serialise { get; init; }

    public string Reason { get; init; } = string.Empty;

    public string Notice { get; init; } = string.Empty;

    public byte[] Login { get; init; } = [];

    public byte[] TrustedLogins { get; init; } = [];

    public string OpenPullRequest { get; init; } = string.Empty;

    public byte[] IssueJson { get; init; } = [];

    public byte[] PullRequestJson { get; init; } = [];

    public IReadOnlyList<byte[]> Fields { get; init; } = [];

    public byte[]? Records { get; init; }

    // The answer oneshot reads: "pr-path", the verdict, counter, status-log item type, number and status, 1 or 0 for
    // serialise, the died reason, the notice, the login, the trusted logins, the pivot's pull request, the Issue JSON,
    // the pull request JSON, the count of read fields and those fields, each NUL-ended, then the records when there are
    // any (each already NUL-ended)
    public byte[] Answer()
    {
        List<byte> answer = [];
        string[] texts =
        [
            "pr-path",
            this.Verdict,
            this.Counter,
            this.LogType,
            this.LogNumber,
            this.Status,
            this.Serialise ? "1" : "0",
            this.Reason,
            this.Notice,
        ];

        foreach (string text in texts)
        {
            Add(answer: answer, value: Encoding.UTF8.GetBytes(text));
        }

        Add(answer: answer, value: this.Login);
        Add(answer: answer, value: this.TrustedLogins);
        Add(answer: answer, value: Encoding.ASCII.GetBytes(this.OpenPullRequest));
        Add(answer: answer, value: this.IssueJson);
        Add(answer: answer, value: this.PullRequestJson);
        Add(answer: answer, value: Encoding.ASCII.GetBytes(RestRun.Number(this.Fields.Count)));

        foreach (byte[] field in this.Fields)
        {
            Add(answer: answer, value: field);
        }

        answer.AddRange(this.Records ?? []);

        return [.. answer];
    }

    private static void Add(List<byte> answer, byte[] value)
    {
        answer.AddRange(value);
        answer.Add(0);
    }
}
