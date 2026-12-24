using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Unicode;

namespace Credfeto.Orchestrator.Run;

// The Discord blocked notice of main's direct pull-request path (slice 122 of ~128 of #252), for a pull request whose
// Blocked side the run answered blocked or blocked-unmarked, run by the tool's run for the child oneshot whose loop it
// drives, as that oneshot's bash ran notify_discord_blocked_item "PullRequest" <number> (lib/discord): the webhook list
// bash resolved, the marker's [ -f ], gh's pr view of the title, labels and comments, the tool's discord item-field and
// slice reads of them and its checks priority-for-labels, the Workflow-board sub-status as board_substatus_for_item
// (lib/workflow-board) gives it from bash's per-tick board caches (the paged board listing, gh's and the tool's
// board-item-statuses reads, and the item's own card, gh's and the tool's board-item-card read), the tool's discord
// payload blocked-item, curl to each webhook, mkdir -p of the session directory and the marker. Each command runs with
// the child's environment, in its working directory, with the signal mask and dispositions bash's children got, its
// output going where bash's went, and lib's warning lines are printed here, in bash's order: those before the payload
// command, whose stderr is the first a command writes to, held until it runs. The answer is the fields
// "blocked-notice" and the verdict, each ended by a NUL: posted (the payload sent, or tried, and the marker written),
// skipped (no webhook, or the marker there: nothing ran), unbuilt (the payload command failed: its two warnings, no
// marker), failed (the payload command printed what bash's $(...) would warn about) or refused when the run cannot run
// it exactly as bash would: nothing has been printed or changed then (the reads before the payload command may have
// run, which change nothing), and bash posts the notice itself. It refuses for a PATH or HOME that is not UTF-8, the
// tool not found as bash finds it, another working directory, standard files, umask or cgroup, an environment holding
// a variable one of the notice's bash functions declares local or an exported function bash would run in place of gh,
// curl, mkdir, the tool (named without a "/") or a builtin, a board option list that does not match its count, a
// REPO_FULL that is not UTF-8, a marker the redirection could not open (something already there that is not a regular
// file, or a session directory that is not one this process may create a file in), and a read printing a NUL (bash's
// warning names lib's path and line) or text that is not UTF-8 where bash matches patterns on it.
public sealed class PullRequestBlockedNotice
{
    public const string Posted = "posted";

    public const string Skipped = "skipped";

    public const string Unbuilt = "unbuilt";

    public const string Failed = "failed";

    public const string Refused = "refused";

    private const byte UNIT_SEPARATOR = 0x1f;

    private const byte RECORD_SEPARATOR = 0x1e;

    // The most options a board's Status field may have in a request
    private const int MAX_OPTIONS = 999;

    // Bash's builtins (bash 5.3's compgen -b) and the commands the notice runs by name, in ordinal order: an exported
    // function of one of these names is what bash runs in its place
    private static readonly string[] Shadowed =
    [
        ".",
        ":",
        "[",
        "alias",
        "bg",
        "bind",
        "break",
        "builtin",
        "caller",
        "cd",
        "command",
        "compgen",
        "complete",
        "compopt",
        "continue",
        "curl",
        "declare",
        "dirs",
        "disown",
        "echo",
        "enable",
        "eval",
        "exec",
        "exit",
        "export",
        "false",
        "fc",
        "fg",
        "getopts",
        "gh",
        "hash",
        "help",
        "history",
        "jobs",
        "kill",
        "let",
        "local",
        "logout",
        "mapfile",
        "mkdir",
        "popd",
        "printf",
        "pushd",
        "pwd",
        "read",
        "readarray",
        "readonly",
        "return",
        "set",
        "shift",
        "shopt",
        "source",
        "suspend",
        "test",
        "times",
        "trap",
        "true",
        "type",
        "typeset",
        "ulimit",
        "umask",
        "unalias",
        "unset",
        "wait",
    ];

    // The local variables of the functions bash runs the notice through: notify_discord_blocked_item,
    // blocked_marker_file_path, build_item_url, gh_noun_for_item_type, discord_item_field, discord_text_slice,
    // _discord_text_from_tool, priority_for_labels, _checks_tool_answers, board_substatus_for_item,
    // fetch_board_item_statuses, board_item_statuses_page, _discovery_tool_read, _wf_lookup_item_on_board,
    // _wf_read_item_card, workflow_status_name_for_option_id, build_discord_blocked_item_payload,
    // _discord_payload_from_tool and _discord_post
    private static readonly string[] Locals =
    [
        "card",
        "checks_tool_output",
        "checks_tool_status",
        "command",
        "cursor",
        "cursor_args",
        "delivered",
        "entry_key",
        "entry_opt",
        "field",
        "gh_noun",
        "has_next_page",
        "input",
        "item_id",
        "item_json",
        "item_title",
        "item_type",
        "key",
        "kind",
        "labels_json",
        "marker_file",
        "max_len",
        "name",
        "next_cursor",
        "opt_id",
        "page_json",
        "page_listing",
        "pattern",
        "payload",
        "position",
        "presence",
        "priority",
        "query",
        "read",
        "reason",
        "repo",
        "repo_name",
        "repo_owner",
        "response",
        "status",
        "substatus",
        "text",
        "title",
        "total",
        "truncated_reason",
        "type",
        "url",
        "url_list",
        "urls",
        "webhook_url",
    ];

    private readonly IPullRequestBlockedNoticeTools _tools;

    public PullRequestBlockedNotice(IPullRequestBlockedNoticeTools tools)
    {
        this._tools = tools;
    }

    public static byte[] RefusedAnswer => Answer(Refused);

    public byte[] Take(PullRequestBlockedNoticeRequest request, int child)
    {
        BlockedNoticePlan? plan = this.Prepare(request: request, child: child);
        string verdict = plan is null
            ? Refused
            : new BlockedNoticeRun(tools: this._tools, request: request, plan: plan).Run();

        return Answer(verdict);
    }

    // The commands the notice runs, found as bash finds them, and the board's options, or null when bash's notice
    // could differ
    private BlockedNoticePlan? Prepare(PullRequestBlockedNoticeRequest request, int child)
    {
        IReadOnlyList<(byte[] Name, byte[] Id)>? options = Options(request);
        IReadOnlyList<string>? directories = ShellCommands.Directories(path: request.Path, home: request.Home);
        bool readable = Utf8.IsValid(request.RepositoryFull.Span);

        return
            options is null || directories is null || !readable || !this.RunsAsTheChild(request: request, child: child)
            ? null
            : this.Found(request: request, directories: directories, options: options);
    }

    // Whether the commands would run as the child's would: an environment holding none of the notice's names and no
    // function bash would run in place of one of its commands, in the child's working directory, with its standard
    // files, umask and cgroup
    private bool RunsAsTheChild(PullRequestBlockedNoticeRequest request, int child)
    {
        ReadOnlyMemory<byte> command = request.Command;
        bool names = request.Environment.All(entry =>
            !IsLocal(entry.Span) && !IsShadowing(entry: entry.Span, command: command.Span)
        );

        return names
            && this._tools.SameWorkingDirectory(child)
            && this._tools.SameStandardFiles(child)
            && this._tools.SameSettings(child);
    }

    // The plan with the tool bash finds, or null when it finds none; gh, curl and mkdir may be missing, as for bash
    private BlockedNoticePlan? Found(
        PullRequestBlockedNoticeRequest request,
        IReadOnlyList<string> directories,
        IReadOnlyList<(byte[] Name, byte[] Id)> options
    )
    {
        byte[]? command = ShellCommands.Find(
            tools: this._tools,
            command: request.Command.Span,
            directories: directories
        );

        return command is null
            ? null
            : new(
                Command: command,
                GitHub: this._tools.Find(directories: directories, name: "gh"),
                Curl: this._tools.Find(directories: directories, name: "curl"),
                MakeDirectory: this._tools.Find(directories: directories, name: "mkdir"),
                Options: options
            );
    }

    // _WF_OPTION_IDS as bash sent it, in its order: each name and id ended by a unit separator and a record separator,
    // as many as the count says; null when they are not
    private static IReadOnlyList<(byte[] Name, byte[] Id)>? Options(PullRequestBlockedNoticeRequest request)
    {
        int? count = Count(request.OptionCount.Span);
        ReadOnlySpan<byte> rest = request.Options.Span;
        List<(byte[] Name, byte[] Id)> options = [];

        while (count is not null && !rest.IsEmpty)
        {
            int end = rest.IndexOf(RECORD_SEPARATOR);
            ReadOnlySpan<byte> record = end < 0 ? rest : rest[..end];
            int unit = record.IndexOf(UNIT_SEPARATOR);

            if (end < 0 || unit <= 0 || record[(unit + 1)..].Contains(UNIT_SEPARATOR))
            {
                return null;
            }

            options.Add((record[..unit].ToArray(), record[(unit + 1)..].ToArray()));
            rest = rest[(end + 1)..];
        }

        return count == options.Count ? options : null;
    }

    // 0 or 1 to 3 ASCII digits without a leading 0, as bash's ${#...[@]} prints a count; else null
    private static int? Count(ReadOnlySpan<byte> text)
    {
        bool digits =
            !text.IsEmpty && !text.ContainsAnyExceptInRange(lowInclusive: (byte)'0', highInclusive: (byte)'9');
        bool plain = text.Length == 1 || text.Length > 1 && text[0] != (byte)'0';

        if (!digits || !plain || text.Length > 3)
        {
            return null;
        }

        int value = 0;

        foreach (byte digit in text)
        {
            value = value * 10 + (digit - '0');
        }

        return value <= MAX_OPTIONS ? value : null;
    }

    // Whether an environment entry is a function bash exported (BASH_FUNC_<name>%%=) of a builtin's name, gh, curl, mkdir
    // or the tool's when it is named without a "/"
    private static bool IsShadowing(ReadOnlySpan<byte> entry, ReadOnlySpan<byte> command)
    {
        int equals = entry.IndexOf((byte)'=');

        if (equals < 0 || !entry.StartsWith("BASH_FUNC_"u8) || !entry[..equals].EndsWith("%%"u8))
        {
            return false;
        }

        ReadOnlySpan<byte> name = entry["BASH_FUNC_".Length..(equals - "%%".Length)];
        bool tool = !name.IsEmpty && name.SequenceEqual(command) && !command.Contains((byte)'/');

        return tool
            || Array.BinarySearch(
                array: Shadowed,
                value: Encoding.Latin1.GetString(name),
                comparer: StringComparer.Ordinal
            ) >= 0;
    }

    // Whether an environment entry is a variable one of the notice's functions declares local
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
        string answer = "blocked-notice\0" + verdict + "\0";

        return Encoding.ASCII.GetBytes(answer);
    }
}
