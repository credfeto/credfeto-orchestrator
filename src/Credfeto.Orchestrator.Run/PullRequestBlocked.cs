using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The Blocked step of main's direct pull-request path for a pull request whose fields say it carries no Blocked
// (slice 120 of ~127 of #252), run by the tool's run for the child oneshot whose loop it drives, as that oneshot's
// bash ran it: reset_pr_invocation_counts_if_capped (lib/state), then on a pull request seen un-blocked the re-arm,
// clear_blocked_marker and reset_env_unblock_attempts. That is the tool's state marker for the runaway-blocked marker
// (inside $(...), its stdin /dev/null); with the marker present, gh's live labels read piped into grep -q for false
// (item_confirmed_not_blocked_live, lib/github-status), then state clear of the marker and state save-invocations of
// "0 0"; then state clear of the blocked, env-unblocks and env-unblock-cap-notified markers. Each command runs with the
// child's environment, in its working directory, with the signal mask and dispositions bash's children got, its
// output going where bash's went, and the warnings lib/state printed are printed here, in bash's order. The answer is
// the fields "blocked" and the verdict, each ended by a NUL: blocked (the read's fields say Blocked, nothing run),
// still-blocked (the live labels did not confirm it un-blocked), unknown (the marker could not be read, or removed),
// died (save-invocations failed: bash dies, and nothing after it ran), unblocked (the step and the re-arm done), or
// refused (nothing run) when the run cannot run it exactly as bash would: a PATH or HOME that is not UTF-8, a command
// bash would not find (the tool, grep; a missing gh is as bash had it, a failed read), another working directory,
// standard files, umask or cgroup, or an environment holding a variable one of the step's bash functions declares
// local, which bash's commands would get with the function's value. state marker's options all came with it, so none
// can be left out for an older tool (orchestrator_cmd_listed_options): the commands are always run in full.
public sealed class PullRequestBlocked
{
    public const string Blocked = "blocked";

    public const string StillBlocked = "still-blocked";

    public const string Unknown = "unknown";

    public const string Died = "died";

    public const string Unblocked = "unblocked";

    public const string Refused = "refused";

    // state marker's answers (_state_tool_read): present, absent
    private const int PRESENT = 0;

    private const int ABSENT = 1;

    private const string LABELS_FILTER = "[.labels[].name] | index(\"Blocked\") != null";

    // The local variables of the functions bash runs the step through: _reset_invocation_counts_if_capped,
    // _state_marker_present, _state_tool_read, _live_item_blocked_label_status, _state_tool_cleared, _state_tool_write,
    // save_pr_invocation_counts and reset_env_unblock_attempts
    private static readonly string[] Locals =
    [
        "command",
        "gh_noun",
        "idle",
        "item_id",
        "item_repo",
        "item_type",
        "kind",
        "marker_status",
        "orchestrator_cmd_args",
        "query",
        "state_tool_output",
        "state_tool_status",
        "status",
        "text",
        "total",
    ];

    // The markers the re-arm clears, in its order: a pull request's (clear_blocked_marker and
    // reset_env_unblock_attempts), and an Issue's on oneshot's pivot (clear_blocked_marker,
    // clear_issue_blocked_replan_marker and rearm_closed_issue_markers)
    private static readonly string[] PullRequestRearmed = ["blocked", "env-unblocks", "env-unblock-cap-notified"];

    private static readonly string[] IssueRearmed =
    [
        "blocked",
        "blocked-replan",
        "closed-takeover-checked",
        "closed-pr-tagged",
    ];

    private readonly string _itemType;
    private readonly byte[] _noun;
    private readonly string[] _rearmed;
    private readonly IPullRequestBlockedTools _tools;

    public PullRequestBlocked(IPullRequestBlockedTools tools)
        : this(tools: tools, itemType: "PullRequest", noun: "pr"u8.ToArray(), rearmed: PullRequestRearmed) { }

    private PullRequestBlocked(IPullRequestBlockedTools tools, string itemType, byte[] noun, string[] rearmed)
    {
        this._tools = tools;
        this._itemType = itemType;
        this._noun = noun;
        this._rearmed = rearmed;
    }

    // The same step for the Issue oneshot's pivot finds an open pull request for (slice 127 of 128 of #252):
    // reset_issue_invocation_counts_if_capped and the Issue's re-arm
    public static PullRequestBlocked ForIssue(IPullRequestBlockedTools tools)
    {
        return new(tools: tools, itemType: "Issue", noun: "issue"u8.ToArray(), rearmed: IssueRearmed);
    }

    public static byte[] RefusedAnswer => Answer(Refused);

    // Whether the last Take answered blocked or still-blocked (slice 121 of ~128: the Blocked side is then the run's to
    // take, PullRequestBlockedSide)
    public bool LeftBlocked { get; private set; }

    // Whether the last Take answered unblocked (slice 123 of ~132: the stand-off check is then the run's to take,
    // PullRequestStandOff)
    public bool LeftUnblocked { get; private set; }

    // The step for the pull request the run read, whose fields say it carries Blocked when blocked is true
    public byte[] Take(PullRequestBlockedRequest request, bool blocked, int child)
    {
        string verdict = this.Verdict(request: request, blocked: blocked, child: child);
        this.LeftBlocked =
            StringComparer.Ordinal.Equals(x: verdict, y: Blocked)
            || StringComparer.Ordinal.Equals(x: verdict, y: StillBlocked);
        this.LeftUnblocked = StringComparer.Ordinal.Equals(x: verdict, y: Unblocked);

        return Answer(verdict);
    }

    private string Verdict(PullRequestBlockedRequest request, bool blocked, int child)
    {
        if (blocked)
        {
            return Blocked;
        }

        Plan? plan = this.Prepare(request: request, child: child);

        return plan is null ? Refused : this.Run(request: request, plan: plan);
    }

    // The commands the step runs, found as bash finds them, or null when bash's step could differ from the run's
    private Plan? Prepare(PullRequestBlockedRequest request, int child)
    {
        IReadOnlyList<string>? directories = ShellCommands.Directories(path: request.Path, home: request.Home);

        if (directories is null || request.Environment.Any(static entry => IsLocal(entry.Span)))
        {
            return null;
        }

        if (
            !this._tools.SameWorkingDirectory(child)
            || !this._tools.SameStandardFiles(child)
            || !this._tools.SameSettings(child)
        )
        {
            return null;
        }

        byte[]? command = ShellCommands.Find(
            tools: this._tools,
            command: request.Command.Span,
            directories: directories
        );
        byte[]? grep = this._tools.Find(directories: directories, name: "grep");

        return command is null || grep is null
            ? null
            : new(Command: command, GitHub: this._tools.Find(directories: directories, name: "gh"), Grep: grep);
    }

    private string Run(PullRequestBlockedRequest request, Plan plan)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> markerArguments = this.StateArguments(
            request: request,
            command: "marker",
            values: ["--kind", "runaway-blocked"]
        );
        IReadOnlyList<ReadOnlyMemory<byte>> commandEnvironment = ShellCommands.Environment(
            exported: request.Environment,
            commandPath: plan.Command
        );
        int marker = this
            ._tools.ReadFromNull(path: plan.Command, arguments: markerArguments, environment: commandEnvironment)
            .Status;

        if (marker == ABSENT)
        {
            return this.Rearm(request: request, plan: plan);
        }

        if (marker != PRESENT)
        {
            this.Warn(
                request: request,
                text: "state marker failed (exit ",
                status: marker,
                rest: "); taking its answer as unknown"
            );

            return Unknown;
        }

        return this.ConfirmedUnblocked(request: request, plan: plan)
            ? this.Reset(request: request, plan: plan)
            : StillBlocked;
    }

    // item_confirmed_not_blocked_live: gh's live labels into grep -q '^false$'
    private bool ConfirmedUnblocked(PullRequestBlockedRequest request, Plan plan)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> labels =
        [
            "gh"u8.ToArray(),
            this._noun,
            "view"u8.ToArray(),
            request.Number,
            "--repo"u8.ToArray(),
            request.Repository,
            "--json"u8.ToArray(),
            "labels"u8.ToArray(),
            "--jq"u8.ToArray(),
            Encoding.ASCII.GetBytes(LABELS_FILTER),
        ];

        ReadOnlyMemory<byte>? gitHub = Optional(plan.GitHub);
        IReadOnlyList<ReadOnlyMemory<byte>> gitHubEnvironment = plan.GitHub is null
            ? request.Environment
            : ShellCommands.Environment(exported: request.Environment, commandPath: plan.GitHub);
        IReadOnlyList<ReadOnlyMemory<byte>> grepArguments =
        [
            "grep"u8.ToArray(),
            "-q"u8.ToArray(),
            "^false$"u8.ToArray(),
        ];
        IReadOnlyList<ReadOnlyMemory<byte>> grepEnvironment = ShellCommands.Environment(
            exported: request.Environment,
            commandPath: plan.Grep
        );
        int status = this._tools.Pipeline(
            left: gitHub,
            leftArguments: labels,
            leftEnvironment: gitHubEnvironment,
            right: plan.Grep,
            rightArguments: grepArguments,
            rightEnvironment: grepEnvironment
        );

        return status == 0;
    }

    // The marker cleared, then the counters reset: unknown when the marker is kept, died when the counters are not
    // written (save_pr_invocation_counts dies), else the re-arm
    private string Reset(PullRequestBlockedRequest request, Plan plan)
    {
        if (!this.Cleared(request: request, plan: plan, kind: "runaway-blocked"))
        {
            this._tools.Warn([
                .. Encoding.ASCII.GetBytes(this._itemType + " #"),
                .. request.Number.Span,
                .. request.Repository.IsEmpty ? [] : (byte[])[.. " in "u8, .. request.Repository.Span],
                .. ": could not remove its runaway-blocked marker, "u8,
                .. "so its invocation budget is not reset this tick"u8,
            ]);

            return Unknown;
        }

        return this.Written(
            request: request,
            plan: plan,
            command: "save-invocations",
            values: ["--total", "0", "--idle", "0"]
        )
            ? this.Rearm(request: request, plan: plan)
            : Died;
    }

    // clear_blocked_marker and reset_env_unblock_attempts: each marker asked whatever the one before did
    private string Rearm(PullRequestBlockedRequest request, Plan plan)
    {
        foreach (string kind in this._rearmed)
        {
            _ = this.Cleared(request: request, plan: plan, kind: kind);
        }

        return Unblocked;
    }

    // _state_tool_cleared
    private bool Cleared(PullRequestBlockedRequest request, Plan plan, string kind)
    {
        return this.Written(request: request, plan: plan, command: "clear", values: ["--kind", kind]);
    }

    // _state_tool_write with its stdin /dev/null: whether the tool exited 0, else after its warning
    private bool Written(PullRequestBlockedRequest request, Plan plan, string command, IReadOnlyList<string> values)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = this.StateArguments(
            request: request,
            command: command,
            values: values
        );
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ShellCommands.Environment(
            exported: request.Environment,
            commandPath: plan.Command
        );
        int status = this._tools.RunFromNull(path: plan.Command, arguments: arguments, environment: environment);

        if (status == 0)
        {
            return true;
        }

        string text = "state " + command + " failed (exit ";
        this.Warn(request: request, text: text, status: status, rest: "); taking the state change as not made");

        return false;
    }

    // "<ORCHESTRATOR_CMD> <text><status><rest>"
    private void Warn(PullRequestBlockedRequest request, string text, int status, string rest)
    {
        string exit = status.ToString(CultureInfo.InvariantCulture);
        string line = text + exit + rest;
        byte[] message = Encoding.ASCII.GetBytes(line);
        byte[] warning = [.. request.Command.Span, (byte)' ', .. message];
        this._tools.Warn(warning);
    }

    // ORCHESTRATOR_CMD state <command> --session-dir <dir> --type <item type> --id <number>, then the values
    private IReadOnlyList<ReadOnlyMemory<byte>> StateArguments(
        PullRequestBlockedRequest request,
        string command,
        IReadOnlyList<string> values
    )
    {
        return
        [
            request.Command,
            "state"u8.ToArray(),
            Encoding.ASCII.GetBytes(command),
            "--session-dir"u8.ToArray(),
            request.SessionDirectory,
            "--type"u8.ToArray(),
            Encoding.ASCII.GetBytes(this._itemType),
            "--id"u8.ToArray(),
            request.Number,
            .. values.Select(static value => (ReadOnlyMemory<byte>)Encoding.ASCII.GetBytes(value)),
        ];
    }

    // Whether an environment entry is a variable one of the step's functions declares local
    private static bool IsLocal(ReadOnlySpan<byte> entry)
    {
        int equals = entry.IndexOf((byte)'=');

        if (equals <= 0)
        {
            return false;
        }

        string name = Encoding.Latin1.GetString(entry[..equals]);

        return Locals.Contains(value: name, comparer: StringComparer.Ordinal);
    }

    // null for a command not found: both arms are typed ReadOnlyMemory<byte>, so the null cannot convert through
    // byte[] to an empty path
    private static ReadOnlyMemory<byte>? Optional(byte[]? path)
    {
        return path is null ? default(ReadOnlyMemory<byte>?) : new ReadOnlyMemory<byte>(path);
    }

    private static byte[] Answer(string verdict)
    {
        string answer = "blocked\0" + verdict + "\0";

        return Encoding.ASCII.GetBytes(answer);
    }

    [DebuggerDisplay("GitHub={GitHub}")]
    private sealed record Plan(byte[] Command, byte[]? GitHub, byte[] Grep);
}
