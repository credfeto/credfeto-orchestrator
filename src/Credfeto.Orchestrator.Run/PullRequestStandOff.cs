using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The stand-off check of main's direct pull-request path (slice 123 of ~132 of #252), for a pull request whose Blocked
// step the run answered unblocked, run by the tool's run for the child oneshot whose loop it drives, as that oneshot's
// bash ran require_trusted_logins and then pr_standoff_verdict (lib/github) with the run's own read's JSON as main's
// pr_json: get_trusted_logins inside main's $(...), the tool's discovery trusted-logins (stdin /dev/null, the
// temporary ORCHESTRATOR_CFWF_MCP_URL assignment of _discovery_with_orchestrator_cmd, --apps only for a TRUSTED_APPS
// that is not empty) and, when it fails or prints nothing, require_trusted_logins' warning; then trusted_users_from:
// get_trusted_apps' jq -R -s on _trusted_app_lines' lines (the built-in Apps, then TRUSTED_APPS as _split_login_list
// splits and trims it), whose answer is the --argjson apps of jq -c on the trusted logins (stderr /dev/null); then the
// tool's discovery pr-standoff with the JSON piped on its stdin, --trusted-users when jq -c exited 0, and
// pr_standoff_verdict's two warnings. Each command runs with the child's environment, in its working directory, with
// the signal mask and dispositions bash's children got, its output going where bash's went, and the warnings are
// printed here, in bash's order. The answer is the fields "standoff", the verdict and the trusted logins as main's
// trusted_logins holds them, each ended by a NUL: no-trusted-logins (the warning printed, the logins empty),
// human-driven, assigned, none or authorship-unknown (what pr_standoff_verdict leaves in _PR_STANDOFF), or refused
// (the logins empty) when the run cannot run it exactly as bash would: nothing that changes anything has run then (the
// reads may have, which change nothing), and bash runs both functions itself. It refuses for a PATH or HOME that is not
// UTF-8, the tool or jq not found as bash finds them, a TRUSTED_APPS holding a byte that is not ASCII (bash's pattern
// trims read it as its locale reads it), another working directory, standard files, umask or cgroup, an environment
// holding a variable one of the functions declares local or sets, or an exported function bash would run in place of
// jq, the tool (named without a "/") or a builtin, and a NUL in what any command printed (bash drops it with a warning
// naming lib/github's path and line) or a command that could not be started, such as one whose arguments are over the
// kernel's limit (bash prints its own error, naming them too).
public sealed class PullRequestStandOff
{
    public const string NoTrustedLogins = "no-trusted-logins";

    public const string HumanDriven = "human-driven";

    public const string Assigned = "assigned";

    public const string None = "none";

    public const string AuthorshipUnknown = "authorship-unknown";

    public const string Refused = "refused";

    // pr_standoff_verdict's default for an empty PR_CREATOR_LOGIN (${PR_CREATOR_LOGIN:-prpixie})
    private const string DEFAULT_CREATOR = "prpixie";

    private const string CANNOT_TELL = " - cannot tell who is developing the pull request";

    // get_trusted_apps' and trusted_users_from's jq programs, as lib/github's single quotes hold them
    private const string APPS_PROGRAM = "split(\"\\n\") | map(select(length > 0 and . != $creator)) | unique";

    private const string USERS_PROGRAM =
        "\n        if type == \"array\" then\n"
        + "            ($apps | map(ascii_downcase)) as $a\n"
        + "            | map(select(type != \"string\" or ((ascii_downcase) as $l | $a | index($l) == null)))\n"
        + "        else . end";

    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    // The commands the check runs by name, besides bash's builtins and the tool
    private static readonly string[] Commands = ["jq"];

    // _BUILTIN_TRUSTED_APPS, as _trusted_app_lines prints them first
    private static readonly byte[] BuiltInApps =
        "copilot-pull-request-reviewer\ngithub-advanced-security[bot]\n"u8.ToArray();

    // pr_standoff_verdict's answers, as the tool prints them before the x bash adds
    private static readonly string[] Verdicts = [HumanDriven, Assigned, None, AuthorshipUnknown];

    // The local variables of the functions bash runs the check through, and the variables it sets on the way:
    // require_trusted_logins, get_trusted_logins, pr_standoff_verdict, trusted_users_from and _split_login_list
    // (resolve_gh_me returns before its own), main's trusted_logins and count_error, _PR_STANDOFF and
    // _TRUSTED_LOGINS_JSON
    private static readonly string[] Locals =
    [
        "_PR_STANDOFF",
        "_TRUSTED_LOGINS_JSON",
        "answer",
        "cmd_rc",
        "count_error",
        "dotnet_logins",
        "pr_json",
        "remainder",
        "trusted_args",
        "trusted_logins",
        "trusted_users",
        "user",
    ];

    private readonly IPullRequestStandOffTools _tools;

    public PullRequestStandOff(IPullRequestStandOffTools tools)
    {
        this._tools = tools;
    }

    public static byte[] RefusedAnswer => Answer(verdict: Refused, logins: []);

    // The trusted logins the last Take answered none with (slice 124 of ~128: the rest of the pull-request path is then
    // the run's to take, PullRequestRest); null when its answer was anything else
    public byte[]? LeftNone { get; private set; }

    // The check for the pull request whose JSON the run's read held as main's pr_json
    public byte[] Take(PullRequestStandOffRequest request, ReadOnlyMemory<byte> json, int child)
    {
        return this.Take(request: request, json: json, child: child, cached: default);
    }

    // As Take, with the trusted logins get_trusted_logins cached for the repository this tick (_TRUSTED_LOGINS_JSON,
    // slice 127 of 128 of #252), which it then prints instead of reading them again; empty for none
    public byte[] Take(
        PullRequestStandOffRequest request,
        ReadOnlyMemory<byte> json,
        int child,
        ReadOnlyMemory<byte> cached
    )
    {
        this.LeftNone = null;
        Plan? plan = this.Prepare(request: request, child: child);

        return plan is null ? RefusedAnswer : this.Run(request: request, plan: plan, json: json, cached: cached);
    }

    // require_trusted_logins alone, as oneshot's pivot runs it (slice 127 of 128 of #252): the logins (the cached ones
    // when there are any), null after its warning when they could not be read, and whether the run refused
    public (byte[]? Logins, bool Refused) TrustedLoginsOnly(
        PullRequestStandOffRequest request,
        int child,
        ReadOnlyMemory<byte> cached
    )
    {
        Plan? plan = this.Prepare(request: request, child: child);

        if (plan is null)
        {
            return (null, true);
        }

        (byte[]? logins, bool refused) = this.Logins(request: request, plan: plan, cached: cached);

        if (logins is null && !refused)
        {
            this.WarnNoLogins(request);
        }

        return (logins, refused);
    }

    // The commands the check runs, found as bash finds them, or null when bash's check could differ
    private Plan? Prepare(PullRequestStandOffRequest request, int child)
    {
        IReadOnlyList<string>? directories = ShellCommands.Directories(path: request.Path, home: request.Home);
        bool ascii = !request.Apps.Span.ContainsAnyExceptInRange(lowInclusive: (byte)0, highInclusive: (byte)0x7f);

        return directories is null || !ascii || !this.RunsAsTheChild(request: request, child: child)
            ? null
            : this.Found(request: request, directories: directories);
    }

    // Whether the commands would run as the child's would: an environment holding none of the check's names and no
    // function bash would run in place of one of its commands, in the child's working directory, with its standard
    // files, umask and cgroup
    private bool RunsAsTheChild(PullRequestStandOffRequest request, int child)
    {
        ReadOnlyMemory<byte> command = request.Command;
        bool names = request.Environment.All(entry =>
            !IsLocal(entry.Span)
            && !ExportedFunctions.IsShadowing(entry: entry.Span, command: command.Span, commands: Commands)
        );

        return names
            && this._tools.SameWorkingDirectory(child)
            && this._tools.SameStandardFiles(child)
            && this._tools.SameSettings(child);
    }

    // The plan with the tool and jq bash finds, or null when it finds either not
    private Plan? Found(PullRequestStandOffRequest request, IReadOnlyList<string> directories)
    {
        byte[]? command = ShellCommands.Find(
            tools: this._tools,
            command: request.Command.Span,
            directories: directories
        );
        byte[]? jq = this._tools.Find(directories: directories, name: "jq");

        return command is null || jq is null ? null : new(Command: command, Jq: jq);
    }

    private byte[] Run(
        PullRequestStandOffRequest request,
        Plan plan,
        ReadOnlyMemory<byte> json,
        ReadOnlyMemory<byte> cached
    )
    {
        (byte[]? logins, bool refuseLogins) = this.Logins(request: request, plan: plan, cached: cached);

        if (refuseLogins)
        {
            return RefusedAnswer;
        }

        if (logins is null)
        {
            this.WarnNoLogins(request);

            return Answer(verdict: NoTrustedLogins, logins: []);
        }

        (byte[]? users, bool refuseUsers) = this.TrustedUsers(request: request, plan: plan, logins: logins);

        if (refuseUsers)
        {
            return RefusedAnswer;
        }

        string? verdict = this.Verdict(request: request, plan: plan, json: json, users: users);

        if (StringComparer.Ordinal.Equals(x: verdict, y: None))
        {
            this.LeftNone = logins;
        }

        return verdict is null ? RefusedAnswer : Answer(verdict: verdict, logins: logins);
    }

    // require_trusted_logins' warning
    private void WarnNoLogins(PullRequestStandOffRequest request)
    {
        this._tools.Warn([
            .. "Failed to fetch trusted collaborators for "u8,
            .. request.Repository.Span,
            .. " - skipping this item for now"u8,
        ]);
    }

    // get_trusted_logins: its cache when it holds any, else the read
    private (byte[]? Logins, bool Refuse) Logins(
        PullRequestStandOffRequest request,
        Plan plan,
        ReadOnlyMemory<byte> cached
    )
    {
        return cached.IsEmpty ? this.TrustedLogins(request: request, plan: plan) : (cached.ToArray(), false);
    }

    // get_trusted_logins inside $(...): the logins as main's trusted_logins holds them, or null when the tool failed or
    // printed nothing; refuse for a NUL or a tool that could not be started
    private (byte[]? Logins, bool Refuse) TrustedLogins(PullRequestStandOffRequest request, Plan plan)
    {
        List<ReadOnlyMemory<byte>> arguments =
        [
            request.Command,
            "discovery"u8.ToArray(),
            "trusted-logins"u8.ToArray(),
            "--repo"u8.ToArray(),
            request.RepositoryFull,
            "--owner"u8.ToArray(),
            request.Owner,
            "--whitelist"u8.ToArray(),
            request.Whitelist,
            "--creator"u8.ToArray(),
            request.Creator,
        ];

        if (!request.Apps.IsEmpty)
        {
            arguments.AddRange(["--apps"u8.ToArray(), request.Apps]);
        }

        arguments.AddRange(["--attempts"u8.ToArray(), request.Attempts, "--delay-secs"u8.ToArray(), request.Delay]);
        IReadOnlyList<ReadOnlyMemory<byte>> baseEnvironment = Environment(request: request, path: plan.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.WithTemporaryAssignment(
            environment: baseEnvironment,
            name: MCP_URL_VARIABLE,
            value: request.McpUrl.Span
        );
        ChildOutput output = this._tools.ReadFromNull(
            path: plan.Command,
            arguments: arguments,
            environment: environment
        );

        if (Unusable(output))
        {
            return (null, true);
        }

        byte[] logins = CommandSubstitution.Text(output.Output.Span);

        return (output.Status == 0 && logins.Length > 0 ? logins : null, false);
    }

    // trusted_users_from: the trusted users as $(...) keeps them, or null when jq -c did not exit 0; refuse for a NUL
    // or a jq that could not be started
    private (byte[]? Users, bool Refuse) TrustedUsers(PullRequestStandOffRequest request, Plan plan, byte[] logins)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> environment = Environment(request: request, path: plan.Jq);
        ChildOutput apps = this._tools.ReadFromInput(
            path: plan.Jq,
            arguments:
            [
                "jq"u8.ToArray(),
                "-R"u8.ToArray(),
                "-s"u8.ToArray(),
                "--arg"u8.ToArray(),
                "creator"u8.ToArray(),
                request.Creator,
                Encoding.ASCII.GetBytes(APPS_PROGRAM),
            ],
            environment: environment,
            input: AppLines(request.Apps.Span)
        );

        if (Unusable(apps))
        {
            return (null, true);
        }

        ChildOutput users = this._tools.ReadFromInputQuietly(
            path: plan.Jq,
            arguments:
            [
                "jq"u8.ToArray(),
                "-c"u8.ToArray(),
                "--argjson"u8.ToArray(),
                "apps"u8.ToArray(),
                CommandSubstitution.Text(apps.Output.Span),
                Encoding.ASCII.GetBytes(USERS_PROGRAM),
            ],
            environment: environment,
            input: logins
        );

        if (Unusable(users))
        {
            return (null, true);
        }

        return (users.Status == 0 ? CommandSubstitution.Text(users.Output.Span) : null, false);
    }

    // The tool's pr-standoff and pr_standoff_verdict's reading of it: the verdict, after a warning for
    // authorship-unknown when the tool failed or printed something else; null (refuse) for a NUL or a tool that could
    // not be started
    private string? Verdict(PullRequestStandOffRequest request, Plan plan, ReadOnlyMemory<byte> json, byte[]? users)
    {
        byte[] creator = request.Creator.IsEmpty ? Encoding.ASCII.GetBytes(DEFAULT_CREATOR) : request.Creator.ToArray();
        List<ReadOnlyMemory<byte>> arguments =
        [
            request.Command,
            "discovery"u8.ToArray(),
            "pr-standoff"u8.ToArray(),
            "--me"u8.ToArray(),
            request.Login,
            "--email"u8.ToArray(),
            request.Email,
            "--creator"u8.ToArray(),
            creator,
        ];

        if (users is not null)
        {
            arguments.AddRange(["--trusted-users"u8.ToArray(), users]);
        }

        IReadOnlyList<ReadOnlyMemory<byte>> environment = Environment(request: request, path: plan.Command);
        ChildOutput output = this._tools.ReadFromInput(
            path: plan.Command,
            arguments: arguments,
            environment: environment,
            input: json
        );

        if (Unusable(output))
        {
            return null;
        }

        if (output.Status != 0)
        {
            string status = output.Status.ToString(CultureInfo.InvariantCulture);
            string warning = " discovery pr-standoff failed (exit " + status + ")" + CANNOT_TELL;
            this.Warn(request: request, text: warning);

            return AuthorshipUnknown;
        }

        byte[] answer = CommandSubstitution.Text([.. output.Output.Span, (byte)'x']);
        string? verdict = Verdicts.FirstOrDefault(known => IsAnswer(answer: answer, verdict: known));

        if (verdict is null)
        {
            this.Warn(
                request: request,
                text: " discovery pr-standoff printed an answer the shell cannot read" + CANNOT_TELL
            );

            return AuthorshipUnknown;
        }

        return verdict;
    }

    // Whether what $(...) kept is the verdict, its newline and the x bash adds
    private static bool IsAnswer(byte[] answer, string verdict)
    {
        byte[] expected = Encoding.ASCII.GetBytes(verdict + "\nx");

        return answer.AsSpan().SequenceEqual(expected);
    }

    // ORCHESTRATOR_CMD and the text, as pr_standoff_verdict's warnings name the tool
    private void Warn(PullRequestStandOffRequest request, string text)
    {
        byte[] rest = Encoding.ASCII.GetBytes(text);
        this._tools.Warn([.. request.Command.Span, .. rest]);
    }

    // What _trusted_app_lines prints: the built-in Apps, then each login of TRUSTED_APPS as _split_login_list prints it
    // (split at each comma, leading and trailing spaces removed, empty ones left out), each ended by a newline
    private static byte[] AppLines(ReadOnlySpan<byte> apps)
    {
        List<byte> lines = [.. BuiltInApps];
        ReadOnlySpan<byte> remainder = apps;

        while (!remainder.IsEmpty)
        {
            int comma = remainder.IndexOf((byte)',');
            ReadOnlySpan<byte> user = comma < 0 ? remainder : remainder[..comma];
            remainder = comma < 0 ? [] : remainder[(comma + 1)..];
            user = user.Trim((byte)' ');

            if (!user.IsEmpty)
            {
                lines.AddRange(user);
                lines.Add((byte)'\n');
            }
        }

        return [.. lines];
    }

    // What bash would warn about in a way the run cannot: a NUL in the output, or a command it could not start
    private static bool Unusable(ChildOutput output)
    {
        return !output.Started || output.Output.Span.Contains((byte)0);
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Environment(PullRequestStandOffRequest request, byte[] path)
    {
        return ShellCommands.Environment(exported: request.Environment, commandPath: path);
    }

    // Whether an environment entry is a variable one of the check's functions declares local or sets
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

    private static byte[] Answer(string verdict, ReadOnlySpan<byte> logins)
    {
        string text = "standoff\0" + verdict + "\0";
        byte[] head = Encoding.ASCII.GetBytes(text);

        return [.. head, .. logins, 0];
    }

    [DebuggerDisplay("Command={Command}")]
    private sealed record Plan(byte[] Command, byte[] Jq);
}
