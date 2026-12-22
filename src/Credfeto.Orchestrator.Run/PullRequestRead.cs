using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Unicode;
using Credfeto.Orchestrator.Config;

namespace Credfeto.Orchestrator.Run;

// The pull request read of main's direct pull-request path (slice 119 of ~126 of #252), run by the tool's run for the
// child oneshot whose loop it drives, as that oneshot's bash ran it: fetch_pr_json's gh pr view with its retries and
// sleeps (lib/github's fetch_pr_fields_json, inside main's $(...)), then read_pr_fields (lib/github): $(mktemp), the
// tool's discovery pr-fields (pr-fields-for --me with a login) with the pull request on its stdin and its stdout on that
// file, the file's NUL-ended records, rm -f, and its three checks; then whether the pull request is open (main's
// $(pr_field state) is OPEN). Each command runs with the child's environment, in its working directory, with the
// signal mask and dispositions bash's children got. The answer is the fields "read", the verdict (fetch-failed,
// fields-failed, closed or open), why the fields could not be read (mktemp, exit:<status>, count:<records> or blocked,
// else empty) and the descriptor of this process holding the pull request's JSON as main's pr_json held it, a NUL,
// and, for closed and open, the tool's fields as it printed them; each field ended by a NUL. A request the run cannot
// answer exactly as bash would read (another item's, values that are not plain decimal numbers, a PATH or HOME that
// is not UTF-8, a command bash would not find, another working directory) gets the verdict "refused", with nothing
// run: the child then reads the pull request itself.
public sealed class PullRequestRead
{
    public const string FetchFailed = "fetch-failed";

    public const string FieldsFailed = "fields-failed";

    public const string Closed = "closed";

    public const string Open = "open";

    public const string Refused = "refused";

    // fetch_pr_json's fields
    private const string JSON_FIELDS =
        "state,title,body,isDraft,labels,headRefOid,headRefName,baseRefName,comments,reviews,reviewDecision,"
        + "reviewRequests,assignees,milestone,statusCheckRollup,mergeable,mergeStateStatus,autoMergeRequest,author,"
        + "commits,files,isCrossRepository,closingIssuesReferences";

    // The fields pr-fields prints, and pr-fields-for with the assignee answer last
    private const int FIELDS = 20;

    private const int FIELDS_FOR = 21;

    // The field holding whether the pull request carries Blocked (true or false), and its state
    private const int BLOCKED_FIELD = 10;

    private const int STATE_FIELD = 0;

    private const int MAX_DIGITS = 9;

    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    private readonly IPullRequestReadTools _tools;

    public PullRequestRead(IPullRequestReadTools tools)
    {
        this._tools = tools;
    }

    public static byte[] RefusedAnswer => Answer(verdict: Refused, reason: string.Empty, descriptor: string.Empty);

    public byte[] Read(PullRequestReadRequest request, int child)
    {
        Plan? plan = this.Prepare(request: request, child: child);

        return plan is null ? RefusedAnswer : this.Run(request: request, plan: plan);
    }

    // The commands the read runs, found as bash finds them, or null when bash's read could differ from the run's
    private Plan? Prepare(PullRequestReadRequest request, int child)
    {
        if (!Plain(request.Attempts.Span, out int attempts) || !Plain(request.Delay.Span, out int delay))
        {
            return null;
        }

        if (!OperatingSystem.IsLinux() || request.Path is not { } path || !Utf8.IsValid(path.Span))
        {
            return null;
        }

        if (request.Home is { } home && !Utf8.IsValid(home.Span))
        {
            return null;
        }

        IReadOnlyList<string>? directories = RequiredTools.Directories(
            path: Encoding.UTF8.GetString(path.Span),
            home: request.Home is { } given ? Encoding.UTF8.GetString(given.Span) : null,
            refusal: out _
        );

        if (directories is null || !this._tools.SameWorkingDirectory(child))
        {
            return null;
        }

        byte[]? sleep = attempts > 1 && delay > 0 ? this._tools.Find(directories: directories, name: "sleep") : [];
        byte[]? makeTemporary = this._tools.Find(directories: directories, name: "mktemp");
        byte[]? remove = this._tools.Find(directories: directories, name: "rm");
        byte[]? command = this.FindCommand(command: request.Command.Span, directories: directories);

        if (sleep is null || makeTemporary is null || remove is null || command is null)
        {
            return null;
        }

        return new(
            Attempts: attempts,
            Delay: delay,
            GitHub: this._tools.Find(directories: directories, name: "gh"),
            Sleep: sleep,
            MakeTemporary: makeTemporary,
            Remove: remove,
            Command: command
        );
    }

    // bash runs a command name holding a "/" as it is, else the first it finds in PATH
    private byte[]? FindCommand(ReadOnlySpan<byte> command, IReadOnlyList<string> directories)
    {
        if (command.Contains((byte)'/'))
        {
            return this._tools.CanRun(command) ? command.ToArray() : null;
        }

        return command.IsEmpty || !Utf8.IsValid(command)
            ? null
            : this._tools.Find(directories: directories, name: Encoding.UTF8.GetString(command));
    }

    private byte[] Run(PullRequestReadRequest request, Plan plan)
    {
        (bool fetched, byte[] json) = this.Fetch(request: request, plan: plan);

        if (!fetched)
        {
            return this.HandBack(verdict: FetchFailed, reason: string.Empty, json: json, fields: []);
        }

        (string? reason, byte[] fields, IReadOnlyList<byte[]> records) = this.ReadFields(
            request: request,
            plan: plan,
            json: json
        );

        if (reason is not null)
        {
            return this.HandBack(verdict: FieldsFailed, reason: reason, json: json, fields: []);
        }

        string verdict = CommandSubstitution.Text(records[STATE_FIELD]).AsSpan().SequenceEqual("OPEN"u8)
            ? Open
            : Closed;

        return this.HandBack(verdict: verdict, reason: string.Empty, json: json, fields: fields);
    }

    // fetch_pr_json inside main's $(...): gh pr view up to the attempts, a sleep between two when the delay is above 0;
    // what the function printed (each sleep's output, then gh's $(...) of the attempt that worked) as main's $(...)
    // keeps it, and whether an attempt worked
    private (bool Fetched, byte[] Json) Fetch(PullRequestReadRequest request, Plan plan)
    {
        List<byte> printed = [];

        for (int attempt = 1; attempt <= plan.Attempts; ++attempt)
        {
            if (plan.GitHub is not null)
            {
                ChildOutput output = this._tools.Capture(
                    path: plan.GitHub,
                    arguments:
                    [
                        "gh"u8.ToArray(),
                        "pr"u8.ToArray(),
                        "view"u8.ToArray(),
                        request.Number,
                        "--repo"u8.ToArray(),
                        request.Repository,
                        "--json"u8.ToArray(),
                        Encoding.ASCII.GetBytes(JSON_FIELDS),
                    ],
                    environment: Environment(request.Environment, commandPath: plan.GitHub)
                );

                if (output.Status == 0)
                {
                    printed.AddRange(CommandSubstitution.Text(output.Output.Span));

                    return (true, CommandSubstitution.Text(printed.ToArray()));
                }
            }

            if (attempt < plan.Attempts && plan.Delay > 0)
            {
                ChildOutput slept = this._tools.CaptureAsIs(
                    path: plan.Sleep,
                    arguments: ["sleep"u8.ToArray(), request.Delay],
                    environment: Environment(request.Environment, commandPath: plan.Sleep)
                );
                printed.AddRange(slept.Output.Span);
            }
        }

        return (false, CommandSubstitution.Text(printed.ToArray()));
    }

    // read_pr_fields: why it returned 1 (null when it read them), the tool's output and its records
    private (string? Reason, byte[] Fields, IReadOnlyList<byte[]> Records) ReadFields(
        PullRequestReadRequest request,
        Plan plan,
        byte[] json
    )
    {
        ChildOutput made = this._tools.CaptureAsIs(
            path: plan.MakeTemporary,
            arguments: ["mktemp"u8.ToArray()],
            environment: Environment(request.Environment, commandPath: plan.MakeTemporary)
        );

        if (made.Status != 0)
        {
            return ("mktemp", [], []);
        }

        byte[] file = CommandSubstitution.Text(made.Output.Span);
        bool forLogin = !request.Login.IsEmpty;
        int status = this._tools.RunPipedToFile(
            path: plan.Command,
            arguments: FieldsArguments(request),
            environment: ChildEnvironment.WithTemporaryAssignment(
                environment: Environment(request.Environment, commandPath: plan.Command),
                name: MCP_URL_VARIABLE,
                value: request.McpUrl.Span
            ),
            input: json,
            file: file
        );
        byte[] fields = status == 0 ? this._tools.ReadAll(file) ?? [] : [];
        _ = this._tools.RunAsIs(
            path: plan.Remove,
            arguments: ["rm"u8.ToArray(), "-f"u8.ToArray(), file],
            environment: Environment(request.Environment, commandPath: plan.Remove)
        );

        if (status != 0)
        {
            return ("exit:" + status.ToString(CultureInfo.InvariantCulture), [], []);
        }

        IReadOnlyList<byte[]> records = Records(fields);
        int expected = forLogin ? FIELDS_FOR : FIELDS;

        if (records.Count != expected)
        {
            return ("count:" + records.Count.ToString(CultureInfo.InvariantCulture), [], []);
        }

        if (
            !records[BLOCKED_FIELD].AsSpan().SequenceEqual("true"u8)
            && !records[BLOCKED_FIELD].AsSpan().SequenceEqual("false"u8)
        )
        {
            return ("blocked", [], []);
        }

        return (null, fields, records);
    }

    // read_pr_fields' tool call: pr-fields-for with the login when there is one, else pr-fields
    private static ReadOnlyMemory<byte>[] FieldsArguments(PullRequestReadRequest request)
    {
        return request.Login.IsEmpty
            ? [request.Command, "discovery"u8.ToArray(), "pr-fields"u8.ToArray()]
            :
            [
                request.Command,
                "discovery"u8.ToArray(),
                "pr-fields-for"u8.ToArray(),
                "--me"u8.ToArray(),
                request.Login,
            ];
    }

    private byte[] HandBack(string verdict, string reason, byte[] json, byte[] fields)
    {
        int descriptor = this._tools.HandBack([.. json, 0, .. fields]);

        return descriptor < 0
            ? RefusedAnswer
            : Answer(verdict: verdict, reason: reason, descriptor: descriptor.ToString(CultureInfo.InvariantCulture));
    }

    private static byte[] Answer(string verdict, string reason, string descriptor)
    {
        return Encoding.ASCII.GetBytes("read\0" + verdict + "\0" + reason + "\0" + descriptor + "\0");
    }

    // The environment bash gave the command at commandPath: its exported variables, "_" the command's path
    private static IReadOnlyList<ReadOnlyMemory<byte>> Environment(
        IReadOnlyList<ReadOnlyMemory<byte>> exported,
        ReadOnlyMemory<byte> commandPath
    )
    {
        return ChildEnvironment.WithAssignment(environment: exported, name: "_", value: commandPath.Span);
    }

    // mapfile -d '' -t: each NUL-ended record, and what follows the last NUL when it is not empty
    public static IReadOnlyList<byte[]> Records(ReadOnlySpan<byte> bytes)
    {
        List<byte[]> records = [];

        while (!bytes.IsEmpty)
        {
            int end = bytes.IndexOf((byte)0);

            if (end < 0)
            {
                records.Add(bytes.ToArray());

                break;
            }

            records.Add(bytes[..end].ToArray());
            bytes = bytes[(end + 1)..];
        }

        return records;
    }

    // A count or delay as bash's tests read it the same way whatever the locale: 0, or ASCII digits with no leading 0
    public static bool Plain(ReadOnlySpan<byte> text, out int value)
    {
        value = 0;

        if (text.IsEmpty || text.Length > MAX_DIGITS || text[0] == (byte)'0' && text.Length > 1)
        {
            return false;
        }

        foreach (byte digit in text)
        {
            if (digit is < (byte)'0' or > (byte)'9')
            {
                return false;
            }

            value = value * 10 + digit - '0';
        }

        return true;
    }

    [DebuggerDisplay("Attempts={Attempts}, Delay={Delay}")]
    private sealed record Plan(
        int Attempts,
        int Delay,
        byte[]? GitHub,
        byte[] Sleep,
        byte[] MakeTemporary,
        byte[] Remove,
        byte[] Command
    );
}
