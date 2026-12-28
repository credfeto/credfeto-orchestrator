using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Unicode;

namespace Credfeto.Orchestrator.Run;

// One run of notify_discord_blocked_item "PullRequest" <number> for PullRequestBlockedNotice (slice 122 of ~128 of
// #252): the request, its plan and the warning lines held until the payload command runs
internal sealed class BlockedNoticeRun
{
    private const string ITEM_TYPE = "PullRequest";

    // ChildProcess's status for a command bash did not find
    private const int NOT_FOUND = 127;

    private static readonly byte[] NoLabels = "[]"u8.ToArray();

    private static readonly byte[] NoReason = Encoding.UTF8.GetBytes(
        "No reason found in the automation's own comments - check the item's labels and comment history on GitHub."
    );

    private readonly List<byte[]> _held = [];

    public BlockedNoticeRun(
        IPullRequestBlockedNoticeTools tools,
        PullRequestBlockedNoticeRequest request,
        BlockedNoticePlan plan
    )
    {
        this.Tools = tools;
        this.Request = request;
        this.Plan = plan;
    }

    public IPullRequestBlockedNoticeTools Tools { get; }

    public PullRequestBlockedNoticeRequest Request { get; }

    public BlockedNoticePlan Plan { get; }

    // The verdict
    public string Run()
    {
        byte[] marker =
        [
            .. this.Request.SessionDirectory.Span,
            .. "/PullRequest_"u8,
            .. this.Request.Number.Span,
            .. ".blocked"u8,
        ];

        if (this.Request.Webhooks.IsEmpty || this.Tools.IsRegularFile(marker))
        {
            return PullRequestBlockedNotice.Skipped;
        }

        if (this.Tools.Exists(marker) || !this.Tools.IsWritableDirectory(this.Request.SessionDirectory.Span))
        {
            return PullRequestBlockedNotice.Refused;
        }

        BlockedNoticeFields? fields = this.Fields();

        return fields is null ? PullRequestBlockedNotice.Refused : this.Post(fields: fields, marker: marker);
    }

    // A warning line, printed when the payload command runs
    public void Hold(byte[] message)
    {
        this._held.Add(message);
    }

    // What gh printed for these arguments and its status: the tool's github-api (#2348), stdin /dev/null
    public ChildOutput GitHub(IReadOnlyList<ReadOnlyMemory<byte>> arguments)
    {
        return this.Tools.Capture(
            path: this.Plan.Command,
            arguments: [this.Request.Command, "github-api"u8.ToArray(), .. arguments],
            environment: this.Environment(this.Plan.Command)
        );
    }

    // The environment bash gave the command at path
    public IReadOnlyList<ReadOnlyMemory<byte>> Environment(byte[] path)
    {
        return ShellCommands.Environment(exported: this.Request.Environment, commandPath: path);
    }

    // _discovery_tool_read of the response: the answer, its newlines kept, or null after the warning when the tool
    // gave none the shell can read; refuse for a NUL or text that is not UTF-8. Asynchronous: bash runs it in a process
    // substitution, whose commands ignore SIGINT and SIGQUIT
    public (byte[]? Answer, bool Refuse) DiscoveryRead(
        string read,
        byte[] response,
        IReadOnlyList<ReadOnlyMemory<byte>> options,
        Func<byte[], bool> readable,
        bool asynchronous
    )
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            this.Request.Command,
            "discovery"u8.ToArray(),
            Encoding.ASCII.GetBytes(read),
            .. options,
        ];
        IReadOnlyList<ReadOnlyMemory<byte>> environment = this.Environment(this.Plan.Command);
        ChildOutput output = asynchronous
            ? this.Tools.ReadFromInputAsynchronously(
                path: this.Plan.Command,
                arguments: arguments,
                environment: environment,
                input: response
            )
            : this.Tools.ReadFromInput(
                path: this.Plan.Command,
                arguments: arguments,
                environment: environment,
                input: response
            );
        byte[] text = output.Output.ToArray();

        if (HasNul(text) || !Utf8.IsValid(text))
        {
            return (null, true);
        }

        if (output.Status != 0)
        {
            this.Hold(this.Tool(" discovery " + read + " could not read the response (exit " + Exit(output) + ")"));

            return (null, false);
        }

        if (!readable(text))
        {
            this.Hold(this.Tool(" discovery " + read + " printed an answer the shell cannot read"));

            return (null, false);
        }

        return (text, false);
    }

    public static bool HasNul(ReadOnlySpan<byte> output)
    {
        return output.Contains((byte)0);
    }

    // What notify_discord_blocked_item hands the payload builder, or null to refuse
    private BlockedNoticeFields? Fields()
    {
        byte[]? json = this.ItemJson();
        byte[]? title = json is null ? null : this.Title(json);

        if (json is null || title is null)
        {
            return null;
        }

        byte[]? labels = this.Field(field: "labels", json: json);

        if (labels is null)
        {
            return null;
        }

        byte[] given = OrDefault(text: labels, empty: NoLabels);

        if (this.Priority(given) is not { } priority)
        {
            return null;
        }

        BlockedNoticeBoard board = new(this);

        if (board.Substatus() is not { } substatus)
        {
            return null;
        }

        if (this.Field(field: "last-comment-body", json: json) is not { } reason)
        {
            return null;
        }

        byte[] kept = OrDefault(text: reason, empty: NoReason);
        byte[]? cut = this.Slice(length: "900", text: kept);

        return cut is null ? null : new(Title: title, Priority: priority, Substatus: substatus, Reason: cut);
    }

    // [ -n "${text}" ] || text=<empty>
    private static byte[] OrDefault(byte[] text, byte[] empty)
    {
        return text.Length > 0 ? text : empty;
    }

    // The title field, "PullRequest #<number>" when it is empty, cut to 240 characters
    private byte[]? Title(byte[] json)
    {
        byte[]? title = this.Field(field: "title", json: json);

        if (title is null)
        {
            return null;
        }

        byte[] numbered = [.. "PullRequest #"u8, .. this.Request.Number.Span];

        byte[] kept = OrDefault(text: title, empty: numbered);

        return this.Slice(length: "240", text: kept);
    }

    // item_json=$(gh pr view <number> --repo "${REPO_FULL}" --json title,labels,comments 2>/dev/null), the tool's
    // github-api since #2348; null to refuse a NUL
    private byte[]? ItemJson()
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            "pr"u8.ToArray(),
            "view"u8.ToArray(),
            this.Request.Number,
            "--repo"u8.ToArray(),
            this.Request.RepositoryFull,
            "--json"u8.ToArray(),
            "title,labels,comments"u8.ToArray(),
        ];
        ChildOutput output = this.GitHub(arguments);

        return HasNul(output.Output.Span) ? null : CommandSubstitution.Text(output.Output.Span);
    }

    // $(discord_item_field <field> "${item_json}" 2>/dev/null)
    private byte[]? Field(string field, byte[] json)
    {
        return this.DiscordText(words: ["item-field", "--field", field], text: json);
    }

    // $(discord_text_slice <length> "${text}" 2>/dev/null)
    private byte[]? Slice(string length, byte[] text)
    {
        return this.DiscordText(words: ["slice", "--max-length", length], text: text);
    }

    // _discord_text_from_tool with the caller's 2>/dev/null, the text as a here-string: what it printed as the caller's
    // $(...) keeps it, empty when the tool did not exit 0 (its warning on the /dev/null, as bash's NUL warning); null to
    // refuse text that is not UTF-8
    private byte[]? DiscordText(IReadOnlyList<string> words, byte[] text)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = this.ToolArguments(verb: "discord", words: words);
        IReadOnlyList<ReadOnlyMemory<byte>> environment = this.Environment(this.Plan.Command);
        ChildOutput output = this.Tools.ReadHereString(
            path: this.Plan.Command,
            arguments: arguments,
            environment: environment,
            text: text
        );
        byte[] kept = output.Status == 0 ? CommandSubstitution.Text(output.Output.Span) : [];

        return Utf8.IsValid(output.Output.Span) ? kept : null;
    }

    // $(priority_for_labels "${labels_json}"): the tool's answer for 0, Undefined for 1, else after the warning; null
    // to refuse a NUL or text that is not UTF-8
    private byte[]? Priority(byte[] labels)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = this.ToolArguments(
            verb: "checks",
            words: ["priority-for-labels"]
        );
        IReadOnlyList<ReadOnlyMemory<byte>> environment = this.Environment(this.Plan.Command);
        ChildOutput output = this.Tools.ReadHereString(
            path: this.Plan.Command,
            arguments: arguments,
            environment: environment,
            text: labels
        );
        bool nul = HasNul(output.Output.Span);

        if (nul || !Utf8.IsValid(output.Output.Span))
        {
            return null;
        }

        if (output.Status is not (0 or 1))
        {
            this.Hold(this.Tool(" checks priority-for-labels failed (exit " + Exit(output) + ")"));
        }

        return output.Status == 0 ? CommandSubstitution.Text(output.Output.Span) : "Undefined"u8.ToArray();
    }

    // The held lines, the payload command, then each webhook's curl, mkdir -p and the marker
    private string Post(BlockedNoticeFields fields, byte[] marker)
    {
        foreach (byte[] line in this._held)
        {
            this.Tools.Warn(line);
        }

        ChildOutput output = this.Tools.ReadFromNull(
            path: this.Plan.Command,
            arguments: this.PayloadArguments(fields),
            environment: this.Environment(this.Plan.Command)
        );

        // A NUL is what bash's $(...) warns about; text that is not UTF-8 it keeps, and splits the status off at the
        // last dot, which no byte of a multibyte character is, so it is posted as it is
        if (HasNul(output.Output.Span))
        {
            return PullRequestBlockedNotice.Failed;
        }

        if (output.Status != 0)
        {
            this.Tools.Warn(this.Tool(" discord payload blocked-item failed (exit " + Exit(output) + ")"));
            this.Tools.Warn([
                .. "Discord: failed to build blocked payload for PullRequest #"u8,
                .. this.Request.Number.Span,
            ]);

            return PullRequestBlockedNotice.Unbuilt;
        }

        this.Send(CommandSubstitution.Text(output.Output.Span));
        this.MakeDirectory();
        this.Tools.WriteMarker(marker);

        return PullRequestBlockedNotice.Posted;
    }

    // _discord_post: curl to each webhook of the list, warned about by position when it fails
    private void Send(byte[] payload)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> urls = WebhookPoster.Split(this.Request.Webhooks);

        for (int position = 1; position <= urls.Count; ++position)
        {
            int status = this.Curl(payload: payload, url: urls[position - 1]);

            if (status == 0)
            {
                continue;
            }

            string target =
                urls.Count > 1 ? " (target " + Number(position) + " of " + Number(urls.Count) + ")" : string.Empty;
            this.Tools.Warn(Encoding.ASCII.GetBytes("Discord webhook notification failed" + target));
        }
    }

    // curl --silent --fail --max-time 5 -H "Content-Type: application/json" -d "${payload}" "${url}" > /dev/null 2>&1
    private int Curl(byte[] payload, ReadOnlyMemory<byte> url)
    {
        if (this.Plan.Curl is not { } curl)
        {
            return NOT_FOUND;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            "curl"u8.ToArray(),
            "--silent"u8.ToArray(),
            "--fail"u8.ToArray(),
            "--max-time"u8.ToArray(),
            "5"u8.ToArray(),
            "-H"u8.ToArray(),
            "Content-Type: application/json"u8.ToArray(),
            "-d"u8.ToArray(),
            payload,
            url,
        ];

        return this.Tools.Run(
            path: curl,
            arguments: arguments,
            environment: this.Environment(curl),
            discardOutput: true
        );
    }

    // mkdir -p "${SESSION_BASE_DIR}" 2>/dev/null || true: nothing when bash did not find it (its message on the null)
    private void MakeDirectory()
    {
        if (this.Plan.MakeDirectory is not { } mkdir)
        {
            return;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            "mkdir"u8.ToArray(),
            "-p"u8.ToArray(),
            this.Request.SessionDirectory,
        ];
        _ = this.Tools.Run(
            path: mkdir,
            arguments: arguments,
            environment: this.Environment(mkdir),
            discardOutput: false
        );
    }

    private IReadOnlyList<ReadOnlyMemory<byte>> PayloadArguments(BlockedNoticeFields fields)
    {
        byte[] url =
        [
            .. "https://github.com/"u8,
            .. this.Request.RepositoryFull.Span,
            .. "/pull/"u8,
            .. this.Request.Number.Span,
        ];

        return
        [
            this.Request.Command,
            "discord"u8.ToArray(),
            "payload"u8.ToArray(),
            "blocked-item"u8.ToArray(),
            "--title"u8.ToArray(),
            (byte[])[.. "Blocked: "u8, .. fields.Title],
            "--url"u8.ToArray(),
            url,
            "--repository"u8.ToArray(),
            this.Request.RepositoryFull,
            "--type"u8.ToArray(),
            Encoding.ASCII.GetBytes(ITEM_TYPE),
            "--priority"u8.ToArray(),
            fields.Priority,
            "--substatus"u8.ToArray(),
            fields.Substatus,
            "--reason"u8.ToArray(),
            fields.Reason,
        ];
    }

    // "<ORCHESTRATOR_CMD> <verb> <words>..."
    private IReadOnlyList<ReadOnlyMemory<byte>> ToolArguments(string verb, IReadOnlyList<string> words)
    {
        List<ReadOnlyMemory<byte>> arguments = [this.Request.Command, Encoding.ASCII.GetBytes(verb)];

        foreach (string word in words)
        {
            arguments.Add(Encoding.ASCII.GetBytes(word));
        }

        return arguments;
    }

    // "<ORCHESTRATOR_CMD><text>"
    private byte[] Tool(string text)
    {
        return [.. this.Request.Command.Span, .. Encoding.ASCII.GetBytes(text)];
    }

    private static string Exit(ChildOutput output)
    {
        return Number(output.Status);
    }

    private static string Number(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
