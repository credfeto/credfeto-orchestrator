using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The Blocked side of main's direct pull-request path, less the Discord notice (slice 121 of ~128 of #252), for a pull
// request whose Blocked step the run answered blocked or still-blocked, run by the tool's run for the child oneshot
// whose loop it drives, as that oneshot's bash ran it: try_auto_unblock_env_diagnosed_pr (lib/state), then, unless it
// auto-unblocked, main's "is blocked" line and mark_capped_block_for_forgiveness. That is the tool's predicate
// pr-env-block-image-sha with the pull request's JSON (the run's own read's, as main's pr_json held it) piped on its
// stdin, the tool's podman image-sha of ORCHESTRATOR_IMAGE, the tool's state env-unblock-attempts read; at or over
// MAX_PR_ENV_AUTO_UNBLOCKS the cap notice marker's [ -f ], the warning, the tool's state mark of it and gh's cap
// comment
// (its body from cat and a here-document); under it the tool's state save-env-unblock-attempts, the info line, gh's
// label removal and gh's resumption comment; else the "is blocked" line, the tool's state invocations read and, at or
// over a cap, its state mark of the runaway-blocked marker. Each command runs with the child's environment, in its
// working directory, with the signal mask and dispositions bash's children got, its output going where bash's went,
// and lib/state's lines are printed here, in bash's order. The answer is the fields "blocked-side" and the verdict,
// each ended by a NUL: auto-unblocked (the label removal and comment reached), blocked (the line and the forgiveness
// mark done), blocked-unmarked (the line printed, but the counters the read gave are not numbers bash's test reads as
// this does: the child runs mark_capped_block_for_forgiveness itself, which reads them again), died (the attempts count
// was not written: bash dies, and nothing after it ran) or refused when the run cannot run it exactly as bash would:
// nothing that changes anything has run then (the predicate, the image read and the attempts read may have, which
// change nothing), and bash takes the side itself. It refuses for a cap that is not 1 to 18 ASCII digits, a PATH or
// HOME that is not UTF-8, a command bash would not find (the tool, cat: a missing cat's error line names lib/state's
// path and line; a missing gh is as bash had it, its message on /dev/null), another working directory, standard
// files, umask or cgroup, an environment holding a variable one of the side's bash functions declares local or sets
// (ENV_UNBLOCK_ATTEMPTS, PR_INVOCATION_TOTAL, PR_INVOCATION_IDLE), a NUL in what the predicate, the image read or the
// attempts read printed (bash's warning names its path and line) or an attempts count that is not 0 or 1 to 18 ASCII
// digits without a leading 0 (bash's test and arithmetic could read it otherwise).
public sealed class PullRequestBlockedSide
{
    public const string AutoUnblocked = "auto-unblocked";

    public const string Blocked = "blocked";

    public const string BlockedUnmarked = "blocked-unmarked";

    public const string Died = "died";

    public const string Refused = "refused";

    // The answers of the tool's state and podman reads (_state_tool_read, _podman_tool_answers)
    private const int ANSWERED = 0;

    private const int ANSWERED_NO = 1;

    private const int MAX_DIGITS = 18;

    private const string ITEM_TYPE = "PullRequest";

    private const string UNKNOWN = "); taking its answer as unknown";

    // The local variables of the functions bash runs the side through, and the globals they set:
    // try_auto_unblock_env_diagnosed_pr, pr_json_env_block_image_sha, _predicate_with_orchestrator_cmd,
    // current_agent_image_sha, _podman_tool_answers, load_env_unblock_attempts, _state_tool_read,
    // orchestrator_cmd_listed_options, mark_env_unblock_cap_notified, _state_tool_marked, _state_tool_write,
    // save_env_unblock_attempts, mark_capped_block_for_forgiveness and _load_invocation_counts
    private static readonly string[] Locals =
    [
        "ENV_UNBLOCK_ATTEMPTS",
        "PR_INVOCATION_IDLE",
        "PR_INVOCATION_TOTAL",
        "args",
        "attempts",
        "blocked_sha",
        "cap_notice_marker",
        "command",
        "current_sha",
        "file",
        "files",
        "idle",
        "idle_cap",
        "idle_var",
        "item_id",
        "item_repo",
        "item_type",
        "json",
        "kind",
        "name",
        "orchestrator_cmd_args",
        "podman_tool_output",
        "podman_tool_status",
        "pr_json",
        "query",
        "sha",
        "state_tool_output",
        "state_tool_status",
        "status",
        "stderr_mode",
        "text",
        "total",
        "total_cap",
        "total_var",
    ];

    // The bodies of try_auto_unblock_env_diagnosed_pr's two comments, around the values bash expanded into them
    private static readonly byte[] CapBodyStart = "This PR has been auto-unblocked "u8.ToArray();

    private static readonly byte[] CapBodyEnd = (
        " times after the agent diagnosed an environment/infrastructure failure, "u8
        + "but the same failure recurred each time after the container was rebuilt - "u8
        + "the diagnosis may be wrong (a real code issue, not an environment one). "u8
        + "Leaving Blocked for a human to investigate; no further automatic unblocking will happen for this PR.\n"u8
    ).ToArray();

    private static readonly byte[] UnblockBodyStart = (
        "Automatically unblocked - this PR was blocked for an environment/infrastructure reason "u8 + "(image sha `"u8
    ).ToArray();

    private static readonly byte[] UnblockBodyMiddle = (
        "`), and the agent container has since been rebuilt (now `"u8
    ).ToArray();

    private static readonly byte[] UnblockBodyEnd = "`). Resuming automatically.\n"u8.ToArray();

    private readonly IPullRequestBlockedSideTools _tools;

    public PullRequestBlockedSide(IPullRequestBlockedSideTools tools)
    {
        this._tools = tools;
    }

    public static byte[] RefusedAnswer => Answer(Refused);

    // Whether the last Take answered blocked or blocked-unmarked (slice 122 of ~128: bash then posts the Discord blocked
    // notice, which is then the run's to take, PullRequestBlockedNotice)
    public bool LeftBlocked { get; private set; }

    // The side for the pull request whose JSON the run's read held as main's pr_json
    public byte[] Take(PullRequestBlockedSideRequest request, ReadOnlyMemory<byte> json, int child)
    {
        Plan? plan = this.Prepare(request: request, child: child);
        string verdict = plan is null ? Refused : this.Run(request: request, plan: plan, json: json);
        this.LeftBlocked =
            StringComparer.Ordinal.Equals(x: verdict, y: Blocked)
            || StringComparer.Ordinal.Equals(x: verdict, y: BlockedUnmarked);

        return Answer(verdict);
    }

    // The commands the side runs, found as bash finds them, and the caps, or null when bash's side could differ
    private Plan? Prepare(PullRequestBlockedSideRequest request, int child)
    {
        long[]? caps = Caps(request);
        IReadOnlyList<string>? directories = ShellCommands.Directories(path: request.Path, home: request.Home);

        return caps is null || directories is null || !this.RunsAsTheChild(request: request, child: child)
            ? null
            : this.Found(request: request, directories: directories, caps: caps);
    }

    // Whether the commands would run as the child's would: an environment holding none of the side's names, in the
    // child's working directory, with its standard files, umask and cgroup
    private bool RunsAsTheChild(PullRequestBlockedSideRequest request, int child)
    {
        bool names = request.Environment.All(static entry => !IsLocal(entry.Span));

        return names
            && this._tools.SameWorkingDirectory(child)
            && this._tools.SameStandardFiles(child)
            && this._tools.SameSettings(child);
    }

    // The plan with the tool and cat bash finds, or null when it finds either not
    private Plan? Found(PullRequestBlockedSideRequest request, IReadOnlyList<string> directories, long[] caps)
    {
        byte[]? command = ShellCommands.Find(
            tools: this._tools,
            command: request.Command.Span,
            directories: directories
        );
        byte[]? cat = this._tools.Find(directories: directories, name: "cat");

        return command is null || cat is null
            ? null
            : new(
                Command: command,
                Cat: cat,
                GitHub: this._tools.Find(directories: directories, name: "gh"),
                Ctype: Locale(environment: request.Environment, category: "LC_CTYPE"),
                Collate: Locale(environment: request.Environment, category: "LC_COLLATE"),
                MaxEnvUnblocks: caps[0],
                MaxTotal: caps[1],
                MaxIdle: caps[2]
            );
    }

    // MAX_PR_ENV_AUTO_UNBLOCKS, MAX_PR_TOTAL_INVOCATIONS and MAX_PR_IDLE_INVOCATIONS, or null when one is not a plain
    // number
    private static long[]? Caps(PullRequestBlockedSideRequest request)
    {
        ReadOnlyMemory<byte>[] texts = [request.MaxEnvUnblocks, request.MaxTotal, request.MaxIdle];
        long[] caps = new long[texts.Length];

        for (int i = 0; i < texts.Length; ++i)
        {
            if (!Number(text: texts[i].Span, value: out caps[i]))
            {
                return null;
            }
        }

        return caps;
    }

    private string Run(PullRequestBlockedSideRequest request, Plan plan, ReadOnlyMemory<byte> json)
    {
        string? unblocked = this.TryAutoUnblock(request: request, plan: plan, json: json);

        if (unblocked is not null)
        {
            return unblocked;
        }

        this._tools.Info([
            .. "PR #"u8,
            .. request.Number.Span,
            .. " in "u8,
            .. request.Repository.Span,
            .. " is blocked - skipping (not counting as active work)"u8,
        ]);

        return this.Forgive(request: request, plan: plan);
    }

    // try_auto_unblock_env_diagnosed_pr: auto-unblocked, died or refused, or null when it returned 1
    private string? TryAutoUnblock(PullRequestBlockedSideRequest request, Plan plan, ReadOnlyMemory<byte> json)
    {
        (byte[]? blocked, bool refuseBlocked) = this.BlockedSha(request: request, plan: plan, json: json);

        if (refuseBlocked || blocked is null)
        {
            return refuseBlocked ? Refused : null;
        }

        (byte[]? current, bool refuseCurrent) = this.CurrentSha(request: request, plan: plan);

        if (refuseCurrent || current is null || current.AsSpan().SequenceEqual(blocked))
        {
            return refuseCurrent ? Refused : null;
        }

        (long? attempts, byte[] text, bool refuseAttempts) = this.Attempts(request: request, plan: plan);

        if (refuseAttempts || attempts is not { } count)
        {
            return refuseAttempts ? Refused : null;
        }

        if (count >= plan.MaxEnvUnblocks)
        {
            this.AtCap(request: request, plan: plan, attempts: text);

            return null;
        }

        return this.Unblock(request: request, plan: plan, attempts: count, blocked: blocked, current: current);
    }

    // pr_json_env_block_image_sha: the predicate's output as $(...) keeps it, null when it is empty; refuse for a NUL
    private (byte[]? Sha, bool Refuse) BlockedSha(
        PullRequestBlockedSideRequest request,
        Plan plan,
        ReadOnlyMemory<byte> json
    )
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            request.Command,
            "predicate"u8.ToArray(),
            "pr-env-block-image-sha"u8.ToArray(),
        ];
        IReadOnlyList<ReadOnlyMemory<byte>> environment = Environment(request: request, path: plan.Command);
        ChildOutput output = this._tools.ReadFromInput(
            path: plan.Command,
            arguments: arguments,
            environment: environment,
            input: json
        );
        byte[] sha = CommandSubstitution.Text(output.Output.Span);

        if (HasNul(output))
        {
            return (null, true);
        }

        return (sha.Length == 0 ? null : sha, false);
    }

    // current_agent_image_sha through _podman_tool_answers quiet: the sha as the caller's $(...) keeps it, null when
    // the function did not return 0 (after its warning when the tool gave no answer); refuse for a NUL
    private (byte[]? Sha, bool Refuse) CurrentSha(PullRequestBlockedSideRequest request, Plan plan)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            request.Command,
            "podman"u8.ToArray(),
            "image-sha"u8.ToArray(),
            "--image"u8.ToArray(),
            request.Image,
        ];
        IReadOnlyList<ReadOnlyMemory<byte>> environment = Environment(request: request, path: plan.Command);
        ChildOutput output = this._tools.ReadQuietly(
            path: plan.Command,
            arguments: arguments,
            environment: environment
        );

        if (HasNul(output))
        {
            return (null, true);
        }

        if (output.Status is not (ANSWERED or ANSWERED_NO))
        {
            this.Warn(request: request, text: "podman image-sha failed (exit ", status: output.Status, rest: UNKNOWN);

            return (null, false);
        }

        bool found = output.Status == ANSWERED && !output.Output.IsEmpty;

        return (found ? CommandSubstitution.Text(output.Output.Span) : null, false);
    }

    // load_env_unblock_attempts: the count and its text, or no count after the warnings when the tool gave no
    // answer, and refuse for a NUL or a count that is not a plain number
    private (long? Attempts, byte[] Text, bool Refuse) Attempts(PullRequestBlockedSideRequest request, Plan plan)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            request.Command,
            "state"u8.ToArray(),
            "env-unblock-attempts"u8.ToArray(),
            "--session-dir"u8.ToArray(),
            request.SessionDirectory,
            "--id"u8.ToArray(),
            request.Number,
            "--ctype"u8.ToArray(),
            plan.Ctype,
            "--collate"u8.ToArray(),
            plan.Collate,
        ];
        ChildOutput output = this.StateRead(request: request, plan: plan, arguments: arguments);
        byte[] text = output.Output.ToArray();

        if (HasNul(output))
        {
            return (null, text, true);
        }

        if (output.Status is not (ANSWERED or ANSWERED_NO))
        {
            this._tools.Warn([
                .. Subject(request),
                .. ": could not read how many times Blocked was auto-cleared - leaving it Blocked this tick"u8,
            ]);

            return (null, text, false);
        }

        bool plain = text.Length == 1 || text.Length > 1 && text[0] != (byte)'0';

        if (plain && Number(text: text, value: out long count))
        {
            return (count, text, false);
        }

        return (null, text, true);
    }

    // At the cap: the warning, the notice marker and the comment, once, unless the marker is there
    private void AtCap(PullRequestBlockedSideRequest request, Plan plan, byte[] attempts)
    {
        byte[] marker =
        [
            .. request.SessionDirectory.Span,
            .. "/PullRequest_"u8,
            .. request.Number.Span,
            .. ".env-unblock-cap-notified"u8,
        ];

        if (this._tools.IsRegularFile(marker))
        {
            return;
        }

        this._tools.Warn([
            .. Subject(request),
            .. ": environment auto-unblock already attempted "u8,
            .. attempts,
            .. " times without the underlying failure clearing - leaving Blocked for a human"u8,
        ]);

        if (!this.Marked(request: request, plan: plan, kind: "env-unblock-cap-notified"))
        {
            this._tools.Warn([
                .. "Failed to write the env auto-unblock cap notice marker for PR #"u8,
                .. request.Number.Span,
                .. ": the cap comment is not posted this tick"u8,
            ]);

            return;
        }

        this.Comment(request: request, plan: plan, body: [.. CapBodyStart, .. attempts, .. CapBodyEnd]);
    }

    // Under the cap: the count written (died when it is not), the line, the label removal and the comment
    private string Unblock(
        PullRequestBlockedSideRequest request,
        Plan plan,
        long attempts,
        byte[] blocked,
        byte[] current
    )
    {
        byte[] total = Encoding.ASCII.GetBytes((attempts + 1).ToString(CultureInfo.InvariantCulture));
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            request.Command,
            "state"u8.ToArray(),
            "save-env-unblock-attempts"u8.ToArray(),
            "--session-dir"u8.ToArray(),
            request.SessionDirectory,
            "--id"u8.ToArray(),
            request.Number,
            "--total"u8.ToArray(),
            total,
        ];

        if (!this.Written(request: request, plan: plan, arguments: arguments))
        {
            return Died;
        }

        this._tools.Info([
            .. Subject(request),
            .. ": environment-block image sha "u8,
            .. blocked,
            .. " superseded by "u8,
            .. current,
            .. " - auto-clearing Blocked (attempt "u8,
            .. total,
            .. "/"u8,
            .. request.MaxEnvUnblocks.Span,
            .. ")"u8,
        ]);
        this.GitHub(request: request, plan: plan, words: ["edit", "--remove-label", "Blocked"], body: null);
        this.Comment(
            request: request,
            plan: plan,
            body: [.. UnblockBodyStart, .. blocked, .. UnblockBodyMiddle, .. current, .. UnblockBodyEnd]
        );

        return AutoUnblocked;
    }

    // mark_capped_block_for_forgiveness for a pull request
    private string Forgive(PullRequestBlockedSideRequest request, Plan plan)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            request.Command,
            "state"u8.ToArray(),
            "invocations"u8.ToArray(),
            "--session-dir"u8.ToArray(),
            request.SessionDirectory,
            "--type"u8.ToArray(),
            Encoding.ASCII.GetBytes(ITEM_TYPE),
            "--id"u8.ToArray(),
            request.Number,
            "--ctype"u8.ToArray(),
            plan.Ctype,
            "--collate"u8.ToArray(),
            plan.Collate,
        ];
        ChildOutput output = this.StateRead(request: request, plan: plan, arguments: arguments);

        if (HasNul(output))
        {
            return BlockedUnmarked;
        }

        if (output.Status is not (ANSWERED or ANSWERED_NO))
        {
            this._tools.Warn([
                .. "Could not read the invocation counters of PullRequest #"u8,
                .. request.Number.Span,
                .. In(request),
                .. ": the runaway-blocked marker is not written this time"u8,
            ]);

            return Blocked;
        }

        bool? capped = Capped(text: output.Output.Span, plan: plan);

        return capped switch
        {
            null => BlockedUnmarked,
            true => this.MarkRunaway(request: request, plan: plan),
            false => Blocked,
        };
    }

    // { [ total -ge total_cap ] || [ idle -ge idle_cap ]; } of the read's "${text% *}" and "${text#* }": null when a
    // side the test reads is not a plain number
    private static bool? Capped(ReadOnlySpan<byte> text, Plan plan)
    {
        int last = text.LastIndexOf((byte)' ');
        int first = text.IndexOf((byte)' ');
        ReadOnlySpan<byte> total = last < 0 ? text : text[..last];
        ReadOnlySpan<byte> idle = first < 0 ? text : text[(first + 1)..];

        bool totalRead = Number(text: total, value: out long totalCount);
        bool totalCapped = totalRead && totalCount >= plan.MaxTotal;
        bool? idleCapped = Number(text: idle, value: out long idleCount) ? idleCount >= plan.MaxIdle : null;

        return (totalRead, totalCapped) switch
        {
            (false, _) => null,
            (true, true) => true,
            _ => idleCapped,
        };
    }

    private string MarkRunaway(PullRequestBlockedSideRequest request, Plan plan)
    {
        if (!this.Marked(request: request, plan: plan, kind: "runaway-blocked"))
        {
            this._tools.Warn([
                .. "Failed to write runaway-blocked marker for PullRequest #"u8,
                .. request.Number.Span,
                .. In(request),
                .. ": invocation budget will not auto-reset once a human clears the Blocked label"u8,
            ]);
        }

        return Blocked;
    }

    // gh pr comment <number> --repo <repository> --body "$(cat <<COMMENT ... COMMENT)" 2>/dev/null || true
    private void Comment(PullRequestBlockedSideRequest request, Plan plan, byte[] body)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = ["cat"u8.ToArray()];
        IReadOnlyList<ReadOnlyMemory<byte>> environment = Environment(request: request, path: plan.Cat);
        ChildOutput output = this._tools.ReadHereDocument(
            path: plan.Cat,
            arguments: arguments,
            environment: environment,
            body: body
        );
        byte[] text = CommandSubstitution.Text(output.Output.Span);
        this.GitHub(request: request, plan: plan, words: ["comment"], body: text);
    }

    // gh pr <words> <number> --repo <repository> [--body <body>]: with a body, stderr /dev/null; without one, stdout
    // too; nothing run when bash did not find gh (its not-found message went to the /dev/null)
    private void GitHub(PullRequestBlockedSideRequest request, Plan plan, IReadOnlyList<string> words, byte[]? body)
    {
        if (plan.GitHub is not { } gitHub)
        {
            return;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            "gh"u8.ToArray(),
            "pr"u8.ToArray(),
            Encoding.ASCII.GetBytes(words[0]),
            request.Number,
            "--repo"u8.ToArray(),
            request.Repository,
            .. words.Skip(1).Select(static word => (ReadOnlyMemory<byte>)Encoding.ASCII.GetBytes(word)),
            .. body is null ? [] : (ReadOnlyMemory<byte>[])["--body"u8.ToArray(), body],
        ];
        IReadOnlyList<ReadOnlyMemory<byte>> environment = Environment(request: request, path: gitHub);
        _ = this._tools.Run(path: gitHub, arguments: arguments, environment: environment, discardOutput: body is null);
    }

    // _state_tool_read with its stdin /dev/null: what the tool printed and its status, after the warning when that is
    // not an answer
    private ChildOutput StateRead(
        PullRequestBlockedSideRequest request,
        Plan plan,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments
    )
    {
        IReadOnlyList<ReadOnlyMemory<byte>> environment = Environment(request: request, path: plan.Command);
        ChildOutput output = this._tools.ReadFromNull(
            path: plan.Command,
            arguments: arguments,
            environment: environment
        );

        if (!HasNul(output) && output.Status is not (ANSWERED or ANSWERED_NO))
        {
            string query = Encoding.ASCII.GetString(arguments[2].Span);
            string text = "state " + query + " failed (exit ";
            this.Warn(request: request, text: text, status: output.Status, rest: UNKNOWN);
        }

        return output;
    }

    // _state_tool_marked: state mark of the pull request's <kind> marker
    private bool Marked(PullRequestBlockedSideRequest request, Plan plan, string kind)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            request.Command,
            "state"u8.ToArray(),
            "mark"u8.ToArray(),
            "--session-dir"u8.ToArray(),
            request.SessionDirectory,
            "--type"u8.ToArray(),
            Encoding.ASCII.GetBytes(ITEM_TYPE),
            "--id"u8.ToArray(),
            request.Number,
            "--kind"u8.ToArray(),
            Encoding.ASCII.GetBytes(kind),
        ];

        return this.Written(request: request, plan: plan, arguments: arguments);
    }

    // _state_tool_write with its stdin /dev/null: whether the tool exited 0, else after its warning
    private bool Written(
        PullRequestBlockedSideRequest request,
        Plan plan,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments
    )
    {
        IReadOnlyList<ReadOnlyMemory<byte>> environment = Environment(request: request, path: plan.Command);
        int status = this._tools.RunFromNull(path: plan.Command, arguments: arguments, environment: environment);

        if (status == 0)
        {
            return true;
        }

        string command = Encoding.ASCII.GetString(arguments[2].Span);
        string text = "state " + command + " failed (exit ";
        this.Warn(request: request, text: text, status: status, rest: "); taking the state change as not made");

        return false;
    }

    // "<ORCHESTRATOR_CMD> <text><status><rest>"
    private void Warn(PullRequestBlockedSideRequest request, string text, int status, string rest)
    {
        string exit = status.ToString(CultureInfo.InvariantCulture);
        string line = text + exit + rest;
        byte[] message = Encoding.ASCII.GetBytes(line);
        byte[] warning = [.. request.Command.Span, (byte)' ', .. message];
        this._tools.Warn(warning);
    }

    // "PR #<number> in <repository>", as try_auto_unblock_env_diagnosed_pr names it
    private static byte[] Subject(PullRequestBlockedSideRequest request)
    {
        return [.. "PR #"u8, .. request.Number.Span, .. " in "u8, .. request.Repository.Span];
    }

    // "${item_repo:+ in ${item_repo}}"
    private static byte[] In(PullRequestBlockedSideRequest request)
    {
        return request.Repository.IsEmpty ? [] : [.. " in "u8, .. request.Repository.Span];
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Environment(PullRequestBlockedSideRequest request, byte[] path)
    {
        return ShellCommands.Environment(exported: request.Environment, commandPath: path);
    }

    // A NUL in what a read printed: bash's $(...) drops it with a warning naming lib's path and line
    private static bool HasNul(ChildOutput output)
    {
        return output.Output.Span.Contains((byte)0);
    }

    // 1 to 18 ASCII digits, read as decimal, as bash's test reads them
    private static bool Number(ReadOnlySpan<byte> text, out long value)
    {
        value = 0;

        bool digits = !text.ContainsAnyExceptInRange(lowInclusive: (byte)'0', highInclusive: (byte)'9');

        if (text.IsEmpty || text.Length > MAX_DIGITS || !digits)
        {
            return false;
        }

        foreach (byte digit in text)
        {
            value = value * 10 + (digit - '0');
        }

        return true;
    }

    // "${LC_ALL:-${<category>:-${LANG:-}}}" of the environment bash's commands get
    private static byte[] Locale(IReadOnlyList<ReadOnlyMemory<byte>> environment, string category)
    {
        string[] names = ["LC_ALL", category, "LANG"];

        foreach (string name in names)
        {
            byte[] value = Value(environment: environment, name: name);

            if (value.Length > 0)
            {
                return value;
            }
        }

        return [];
    }

    // The value of the environment's entry for name, empty when it has none
    private static byte[] Value(IReadOnlyList<ReadOnlyMemory<byte>> environment, string name)
    {
        byte[] prefix = Encoding.ASCII.GetBytes(name + "=");

        foreach (ReadOnlyMemory<byte> entry in environment)
        {
            if (entry.Span.StartsWith(prefix))
            {
                return entry.Span[prefix.Length..].ToArray();
            }
        }

        return [];
    }

    // Whether an environment entry is a variable one of the side's functions declares local or sets
    private static bool IsLocal(ReadOnlySpan<byte> entry)
    {
        int equals = entry.IndexOf((byte)'=');

        if (equals <= 0)
        {
            return false;
        }

        string name = Encoding.Latin1.GetString(entry[..equals]);

        return Array.BinarySearch(array: Locals, value: name, comparer: StringComparer.Ordinal) >= 0;
    }

    private static byte[] Answer(string verdict)
    {
        string answer = "blocked-side\0" + verdict + "\0";

        return Encoding.ASCII.GetBytes(answer);
    }

    [DebuggerDisplay("MaxEnvUnblocks={MaxEnvUnblocks}")]
    private sealed record Plan(
        byte[] Command,
        byte[] Cat,
        byte[]? GitHub,
        byte[] Ctype,
        byte[] Collate,
        long MaxEnvUnblocks,
        long MaxTotal,
        long MaxIdle
    );
}
