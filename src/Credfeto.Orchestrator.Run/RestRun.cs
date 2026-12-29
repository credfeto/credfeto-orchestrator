using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// One run of the rest of main's direct pull-request path for PullRequestRest (slice 124 of ~128 of #252): the request,
// the commands found as bash finds them, the pull request's fields from the run's own read, what main's locals and
// bash's per-tick caches hold as the path goes (RestState), and the shapes in which lib's functions run the commands,
// each as bash runs it: the same arguments, environment (with bash's temporary assignments) and standard files. What a
// command substitution keeps is bash's: NUL bytes dropped, the trailing newlines removed. A NUL before anything was
// written refuses (bash would warn with lib's path and line); after that it is dropped without the warning (a known,
// deliberate difference). lib/core's info and warn lines are printed straight away, as bash prints them.
internal sealed partial class RestRun
{
    // ChildProcess's status for a command bash did not find
    public const int NotFound = 127;

    // ChildProcess's status for a command that could not be started
    public const int CannotRun = 126;

    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    private const string GITHUB_API = "github-api";

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> MakeTemporaryArguments =
    [
        Ascii("mktemp"),
        Ascii("--suffix=.json"),
    ];

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> RemoveArguments = [Ascii("rm"), Ascii("-f")];

    public RestRun(
        IPullRequestRestTools tools,
        PullRequestRestRequest request,
        RestPlan plan,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> trustedLogins,
        IReadOnlyList<(byte[] Name, byte[] Id)> options
    )
    {
        this.Options = options;
        this.Tools = tools;
        this.Request = request;
        this.Plan = plan;
        this.Read = read;
        this.TrustedLogins = trustedLogins.ToArray();
        this.State = new(request: request, json: read.Json.ToArray());
    }

    public IPullRequestRestTools Tools { get; }

    // oneshot's pivot check for an unchanged pull request (PullRequestRest's Take): true when the Issue changed
    public Func<bool>? IssueChanged { get; init; }

    public PullRequestRestRequest Request { get; }

    public RestPlan Plan { get; }

    // The run's own read of the pull request: its fields as read_pr_fields left them
    public PullRequestOpenRead Read { get; }

    // main's trusted_logins, as the run's stand-off check left it
    public byte[] TrustedLogins { get; }

    public RestState State { get; }

    // _WF_OPTION_IDS, name and id pairs in bash's iteration order
    public IReadOnlyList<(byte[] Name, byte[] Id)> Options { get; }

    // Whether anything that changes something has run: a refusal is then no longer possible
    public bool Wrote { get; private set; }

    // Marks the first write (a state file, a GitHub write, a Discord post, a sleep that cannot be taken back)
    public void Writes()
    {
        this.Wrote = true;
    }

    // pr_field <name>, as main's $(pr_field ...) keeps it (index into the read's first ten fields)
    public byte[] Field(int index)
    {
        return CommandSubstitution.Text(this.Read.Fields[index].Span);
    }

    // _PR_FIELDS_MERGE[<index>] and _PR_FIELDS_ROUTING[<index>] as bash holds them (no $(...))
    public ReadOnlyMemory<byte> Merge(int index)
    {
        return this.Read.Fields[RestFields.MERGE + index];
    }

    public ReadOnlyMemory<byte> Routing(int index)
    {
        return this.Read.Fields[RestFields.ROUTING + index];
    }

    // The environment bash gave the command at path
    public IReadOnlyList<ReadOnlyMemory<byte>> Environment(byte[] path)
    {
        return ShellCommands.Environment(exported: this.Request.Environment, commandPath: path);
    }

    // The command at path with these arguments (the first its name) and standard files; a NUL in what it printed
    // refuses before the first write and is dropped after it
    public ChildOutput Run(byte[] path, IReadOnlyList<ReadOnlyMemory<byte>> arguments, ShellIo io)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> environment = this.Environment(path);
        ChildOutput output = this.Tools.Shell(path: path, arguments: arguments, environment: environment, io: io);

        return this.Checked(output);
    }

    // As Run, for the one simple command of a $(...) that has no redirection: bash's subshell execs it, and its exec
    // lowers SHLVL by one (ChildEnvironment.ExecLevel)
    private ChildOutput RunInSubstitution(byte[] path, IReadOnlyList<ReadOnlyMemory<byte>> arguments, ShellIo io)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> shell = this.Environment(path);
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.ExecLevel(shell);
        ChildOutput output = this.Tools.Shell(path: path, arguments: arguments, environment: environment, io: io);

        return this.Checked(output);
    }

    // As Run, with VAR=value before the command (bash's temporary assignment)
    public ChildOutput RunAssigning(
        byte[] path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        string name,
        ReadOnlySpan<byte> value,
        ShellIo io
    )
    {
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.WithTemporaryAssignment(
            environment: this.Environment(path),
            name: name,
            value: value
        );

        ChildOutput output = this.Tools.Shell(path: path, arguments: arguments, environment: environment, io: io);

        return this.Checked(output);
    }

    // The tool with "<verb> <words>..." and more arguments
    public ChildOutput Tool(IReadOnlyList<ReadOnlyMemory<byte>> arguments, ShellIo io)
    {
        return this.Run(path: this.Plan.Command, arguments: [this.Request.Command, .. arguments], io: io);
    }

    // _github_read_with_orchestrator_cmd <read> <options> inside the caller's $(...): the MCP URL assigned for the
    // command, stdin /dev/null, stderr this process's; the status and what $(...) kept
    public (int Status, byte[] Text) GitHubRead(IReadOnlyList<ReadOnlyMemory<byte>> words)
    {
        ChildOutput output = this.ToolAssigningUrl(verb: "github", words: words, io: ShellIo.ReadFromNull);

        return (output.Status, CommandSubstitution.Text(output.Output.Span));
    }

    // _checks_read_with_orchestrator_cmd <query> <options> with stdout as io says (captured, or > /dev/null): as
    // GitHubRead
    public (int Status, byte[] Text) ChecksRead(IReadOnlyList<ReadOnlyMemory<byte>> words, ShellIo io)
    {
        ChildOutput output = this.ToolAssigningUrl(verb: "checks", words: words, io: io);

        return (output.Status, CommandSubstitution.Text(output.Output.Span));
    }

    // _predicate_with_orchestrator_cmd <name> <json> <options> with the function's own redirections (outer: stdout
    // captured, thrown away or this process's; stderr /dev/null, the same as stdout or this process's): each --*-file
    // option's content in a file of its own ($(mktemp --suffix=.json), the printf to it), the JSON piped into the
    // tool's predicate, then rm -f of the files; the status (1 when a mktemp failed) and what the tool printed (as it
    // printed it: the caller's own $(...) or x decides what is kept)
    public (int Status, byte[] Output) Predicate(
        string name,
        ReadOnlyMemory<byte> json,
        IReadOnlyList<(string Option, ReadOnlyMemory<byte> Value)> options,
        ShellOutput output,
        ShellErrors errors
    )
    {
        List<byte[]> files = [];
        List<ReadOnlyMemory<byte>> arguments = [Ascii("predicate"), Ascii(name)];

        foreach ((string option, ReadOnlyMemory<byte> value) in options)
        {
            if (!option.EndsWith("-file", StringComparison.Ordinal))
            {
                arguments.AddRange([Ascii(option), value]);

                continue;
            }

            byte[]? file = this.MakeTemporary(output: output, errors: errors);

            if (file is null)
            {
                this.RemoveFiles(files: files, output: output, errors: errors);

                return (1, []);
            }

            files.Add(file);
            _ = this.Tools.WriteFile(path: file, content: value.Span);
            arguments.AddRange([Ascii(option), file]);
        }

        ShellIo piped = ShellIo.Piped(bytes: json, output: output, errors: errors);
        ChildOutput answer = this.Tool(arguments: arguments, io: piped);
        this.RemoveFiles(files: files, output: output, errors: errors);

        return (answer.Status, answer.Output.ToArray());
    }

    // _checks_tool_answers <query> <input> <options>: the tool's checks query with the input as a here-string, stderr
    // /dev/null; the output as the caller's dot keeps it (its trailing newlines too) and the status, 0 or 1, or null
    // after the warning
    public (byte[] Output, int Status)? ChecksText(
        string query,
        ReadOnlySpan<byte> input,
        IReadOnlyList<ReadOnlyMemory<byte>> options
    )
    {
        ChildOutput output = this.WithHereString(
            content: input,
            run: io => this.Tool(arguments: [Ascii("checks"), Ascii(query), .. options], io: io),
            output: ShellOutput.Capture,
            errors: ShellErrors.Null
        );

        if (output.Status is 0 or 1)
        {
            return (DropNul(output.Output.Span), output.Status);
        }

        this.Warn(this.ToolText(" checks " + query + " failed (exit " + Number(output.Status) + ")"));

        return null;
    }

    // _discord_text_from_tool <command> <options> with stdin the here-string of text (null: stdin as the caller gave
    // it, io's) and stderr as the caller's (quiet: 2>/dev/null): what the caller's $(...) kept, or null when the tool
    // did not exit 0 (its warning printed unless quiet)
    public byte[]? DiscordText(
        string command,
        IReadOnlyList<ReadOnlyMemory<byte>> options,
        ReadOnlyMemory<byte>? text,
        bool quiet
    )
    {
        ShellErrors errors = quiet ? ShellErrors.Null : ShellErrors.Inherit;
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = [Ascii("discord"), Ascii(command), .. options];
        ShellIo fromNull = ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: errors);
        ChildOutput output = text is { } here
            ? this.WithHereString(
                content: here.Span,
                run: io => this.Tool(arguments: arguments, io: io),
                output: ShellOutput.Capture,
                errors: errors
            )
            : this.Tool(arguments: arguments, io: fromNull);

        if (output.Status == 0)
        {
            return CommandSubstitution.Text(output.Output.Span);
        }

        if (!quiet)
        {
            this.Warn(this.ToolText(" discord " + command + " failed (exit " + Number(output.Status) + ")"));
        }

        return null;
    }

    // _discord_payload_from_tool <kind> <options> inside the caller's $(...): the payload as kept, or null after the
    // warning
    public byte[]? DiscordPayload(string kind, IReadOnlyList<ReadOnlyMemory<byte>> options)
    {
        ChildOutput output = this.Tool(
            arguments: [Ascii("discord"), Ascii("payload"), Ascii(kind), .. options],
            io: ShellIo.ReadFromNull
        );

        if (output.Status == 0)
        {
            return CommandSubstitution.Text(output.Output.Span);
        }

        this.Warn(this.ToolText(" discord payload " + kind + " failed (exit " + Number(output.Status) + ")"));

        return null;
    }

    // _state_tool_read <query> <options>: what the tool printed (newlines kept) and its status, 0 or 1, or null after
    // the warning (unknown)
    public (byte[] Output, int Status)? StateRead(string query, IReadOnlyList<ReadOnlyMemory<byte>> options)
    {
        ChildOutput output = this.Tool(arguments: [Ascii("state"), Ascii(query), .. options], io: ShellIo.ReadFromNull);

        if (output.Status is 0 or 1)
        {
            return (DropNul(output.Output.Span), output.Status);
        }

        this.Warn(
            this.ToolText(
                " state " + query + " failed (exit " + Number(output.Status) + "); taking its answer as unknown"
            )
        );

        return null;
    }

    // _discovery_tool_read <read> <pattern> <response> <options>: the answer (newlines kept) when the tool exited 0 and
    // readable says the shell's pattern matches it, else null after the warning; asynchronous for a read bash runs in a
    // process substitution
    public byte[]? DiscoveryRead(
        string read,
        ReadOnlyMemory<byte> response,
        IReadOnlyList<ReadOnlyMemory<byte>> options,
        Func<byte[], bool> readable,
        bool asynchronous
    )
    {
        ShellIo io = ShellIo.Piped(bytes: response, output: ShellOutput.Capture, errors: ShellErrors.Null) with
        {
            Asynchronous = asynchronous,
        };
        ChildOutput output = this.Tool(arguments: [Ascii("discovery"), Ascii(read), .. options], io: io);
        byte[] text = DropNul(output.Output.Span);

        if (output.Status != 0)
        {
            this.Warn(
                this.ToolText(
                    " discovery " + read + " could not read the response (exit " + Number(output.Status) + ")"
                )
            );

            return null;
        }

        if (!readable(text))
        {
            this.Warn(this.ToolText(" discovery " + read + " printed an answer the shell cannot read"));

            return null;
        }

        return text;
    }

    // $(date +%s), which bash execs without a fork of the subshell's own
    public byte[] Now()
    {
        ChildOutput output = this.RunInSubstitution(
            path: this.Plan.Date,
            arguments: [Ascii("date"), Ascii("+%s")],
            io: ShellIo.Read
        );

        return CommandSubstitution.Text(output.Output.Span);
    }

    // $(cat <path>) or $(cat <path> 2>/dev/null)
    public byte[] Cat(ReadOnlyMemory<byte> path, bool quiet)
    {
        ShellIo io = quiet ? ShellIo.ReadQuietly : ShellIo.Read;
        ChildOutput output = this.Run(path: this.Plan.Cat, arguments: [Ascii("cat"), path], io: io);

        return CommandSubstitution.Text(output.Output.Span);
    }

    // rm -f <path> 2>/dev/null || true
    public void RemoveQuietly(ReadOnlyMemory<byte> path)
    {
        this.Writes();
        _ = this.Run(path: this.Plan.Remove, arguments: [Ascii("rm"), Ascii("-f"), path], io: ShellIo.Quietly);
    }

    // mkdir -p SESSION_BASE_DIR || die "Failed to create session directory: ..." (mkdir's own error on stderr)
    public void MakeSessionDirectory()
    {
        this.Writes();
        ChildOutput output = this.Run(
            path: this.Plan.MakeDirectory,
            arguments: [Ascii("mkdir"), Ascii("-p"), this.Request.SessionDirectory],
            io: ShellIo.AsIs
        );

        if (output.Status != 0)
        {
            throw new RestDiedException(RestDeaths.SESSION_DIRECTORY);
        }
    }

    // printf '...' > path || die <reason>: the file written, else bash's die
    public void WriteOrDie(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content, string reason)
    {
        this.Writes();

        if (!this.Tools.WriteFile(path: path, content: content))
        {
            throw new RestDiedException(reason);
        }
    }

    // sleep <seconds>
    public void Sleep(ReadOnlyMemory<byte> seconds)
    {
        this.Writes();
        _ = this.Run(path: this.Plan.Sleep, arguments: [Ascii("sleep"), seconds], io: ShellIo.AsIs);
    }

    // The GitHub call bash made with gh <arguments>, made by the tool's github-api (#2348) with the standard files io
    // describes and the MCP URL assigned
    public ChildOutput GitHub(IReadOnlyList<ReadOnlyMemory<byte>> arguments, ShellIo io)
    {
        return this.ToolAssigningUrl(verb: GITHUB_API, words: arguments, io: io);
    }

    // The tool's arguments for that call: its name, github-api, then the arguments
    public IReadOnlyList<ReadOnlyMemory<byte>> GitHubArguments(IReadOnlyList<ReadOnlyMemory<byte>> arguments)
    {
        return [this.Request.Command, Ascii(GITHUB_API), .. arguments];
    }

    // The environment the tool's github-api runs with: the MCP URL assigned
    public IReadOnlyList<ReadOnlyMemory<byte>> GitHubEnvironment()
    {
        return ChildEnvironment.WithTemporaryAssignment(
            environment: this.Environment(this.Plan.Command),
            name: MCP_URL_VARIABLE,
            value: this.Request.McpUrl.Span
        );
    }

    // lib/core's info and warn
    public void Info(ReadOnlySpan<byte> message)
    {
        this.Tools.Info(message);
    }

    public void Warn(ReadOnlySpan<byte> message)
    {
        this.Tools.Warn(message);
    }

    // "<ORCHESTRATOR_CMD><text>"
    public byte[] ToolText(string text)
    {
        return [.. this.Request.Command.Span, .. Encoding.ASCII.GetBytes(text)];
    }

    // "PR #<number> in <repository><text>", main's own lines' start
    public byte[] PullRequestText(string text)
    {
        return
        [
            .. "PR #"u8,
            .. this.Request.Number.Span,
            .. " in "u8,
            .. this.Request.Repository.Span,
            .. Encoding.UTF8.GetBytes(text),
        ];
    }

    public static byte[] Ascii(string text)
    {
        return Encoding.ASCII.GetBytes(text);
    }

    public static string Number(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    public static byte[] DropNul(ReadOnlySpan<byte> output)
    {
        return [.. output.ToArray().Where(static b => b != 0)];
    }

    // A here-string holding content (its newline added) as the command's stdin, closed after it ran
    public ChildOutput WithHereString(
        ReadOnlySpan<byte> content,
        Func<ShellIo, ChildOutput> run,
        ShellOutput output,
        ShellErrors errors
    )
    {
        int descriptor = this.Tools.OpenHereString(content: content, environment: this.Environment(this.Plan.Command));

        if (descriptor < 0)
        {
            return this.Unstarted();
        }

        try
        {
            ShellIo io = ShellIo.FromDescriptor(descriptor: descriptor, output: output, errors: errors);

            return run(io);
        }
        finally
        {
            this.Tools.Close(descriptor);
        }
    }

    // A command that could not be started: refused before the first write, else as bash's failed command
    private ChildOutput Unstarted()
    {
        return this.Wrote
            ? new ChildOutput(Status: CannotRun, Started: false, Output: ReadOnlyMemory<byte>.Empty)
            : throw new RestRefusedException("a command could not be started");
    }

    // What the command printed, checked: one that could not be started, or a NUL, refuses before the first write
    private ChildOutput Checked(ChildOutput output)
    {
        bool refused = output.Output.Span.Contains((byte)0) && !this.Wrote;

        return (output.Started, refused) switch
        {
            (false, _) => this.Unstarted(),
            (true, true) => throw new RestRefusedException("a command printed a NUL"),
            _ => output,
        };
    }

    private ChildOutput ToolAssigningUrl(string verb, IReadOnlyList<ReadOnlyMemory<byte>> words, ShellIo io)
    {
        return this.RunAssigning(
            path: this.Plan.Command,
            arguments: [this.Request.Command, Ascii(verb), .. words],
            name: MCP_URL_VARIABLE,
            value: this.Request.McpUrl.Span,
            io: io
        );
    }

    // $(mktemp --suffix=.json) with the function's stderr (bash execs it without a fork of the subshell's own), or null
    // when it failed or printed nothing usable
    private byte[]? MakeTemporary(ShellOutput output, ShellErrors errors)
    {
        ShellErrors own = OwnErrors(output: output, errors: errors);
        ShellIo io = ShellIo.Of(input: ShellInput.Inherit, output: ShellOutput.Capture, errors: own);
        ChildOutput made = this.RunInSubstitution(
            path: this.Plan.MakeTemporary,
            arguments: MakeTemporaryArguments,
            io: io
        );

        return made.Status == 0 ? CommandSubstitution.Text(made.Output.Span) : null;
    }

    // [ "${#files[@]}" -eq 0 ] || rm -f "${files[@]}", with the function's redirections: its stdout too, the pipe of
    // the $(...) the function runs in (rm -f prints nothing to it)
    private void RemoveFiles(List<byte[]> files, ShellOutput output, ShellErrors errors)
    {
        if (files.Count == 0)
        {
            return;
        }

        ShellErrors own = OwnErrors(output: output, errors: errors);
        ShellIo io = ShellIo.Of(input: ShellInput.Inherit, output: output, errors: own);
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            .. RemoveArguments,
            .. files.Select(static file => (ReadOnlyMemory<byte>)file),
        ];
        _ = this.Run(path: this.Plan.Remove, arguments: arguments, io: io);
    }

    // The stderr the function's own commands get under its redirections: /dev/null when 2>/dev/null, or 2>&1 with
    // stdout thrown away; else this process's (a failing mktemp's message in a 2>&1 capture is printed instead: a rare,
    // known difference)
    private static ShellErrors OwnErrors(ShellOutput output, ShellErrors errors)
    {
        bool quiet = errors == ShellErrors.Null || errors == ShellErrors.Output && output == ShellOutput.Null;

        return quiet ? ShellErrors.Null : ShellErrors.Inherit;
    }
}
