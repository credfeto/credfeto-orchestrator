using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Credfeto.Orchestrator.Run;

// WorkTools' state, discovery, predicate, prompt and gh calls (slice 127 of 128 of #252), as lib/state's
// _state_tool_read and _state_tool_write, lib/github's queued_items_in_repo, _discovery_tool_read,
// fetch_pr_fields_json and _github_read_with_orchestrator_cmd, lib/github-status's predicate calls and lib/prompts'
// _prompt_with_orchestrator_cmd ran them, with their warnings
public sealed partial class WorkTools
{
    private const string PULL_REQUEST_FIELDS =
        "state,title,body,isDraft,labels,headRefOid,headRefName,baseRefName,comments,reviews,reviewDecision,reviewRequests,assignees,milestone,statusCheckRollup,mergeable,mergeStateStatus,autoMergeRequest,author,commits,files,isCrossRepository,closingIssuesReferences";

    public WorkStateAnswer? StateRead(WorkContext context, string query, IReadOnlyList<string> arguments)
    {
        ChildOutput output = ToolProcess.Read(
            path: Bytes(context.Command),
            arguments: Words([context.Command, "state", query, .. arguments]),
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0
        );
        int status = Status(output);
        bool answered = status is 0 or 1 || status == 4 && StringComparer.Ordinal.Equals(x: query, y: "rate-limit");

        if (answered)
        {
            return new WorkStateAnswer(Status: status, Output: Encoding.UTF8.GetString(output.Output.Span));
        }

        this.Warn(
            context.Command + " state " + query + " failed (exit " + Number(status) + "); taking its answer as unknown"
        );

        return null;
    }

    public bool StateWrite(WorkContext context, string command, IReadOnlyList<string> arguments)
    {
        int status = ToolProcess.RunFromNull(
            path: Bytes(context.Command),
            arguments: Words([context.Command, "state", command, .. arguments]),
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0
        );

        if (status == 0)
        {
            return true;
        }

        this.Warn(
            context.Command
                + " state "
                + command
                + " failed (exit "
                + Number(status)
                + "); taking the state change as not made"
        );

        return false;
    }

    public string? LabelNames(WorkContext context, string pullRequestJson)
    {
        byte[] toolPath = Bytes(context.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
            context.Command,
            "discovery",
            "github-response-names",
            "--field",
            "label-names"
        );
        ReadOnlyMemory<byte> toolInput = Bytes(pullRequestJson);
        ChildOutput output = ToolProcess.ReadFromInputQuietly(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0,
            input: toolInput
        );
        int status = Status(output);

        if (status != 0)
        {
            this.Warn(
                context.Command
                    + " discovery github-response-names could not read the response (exit "
                    + Number(status)
                    + ")"
            );

            return null;
        }

        string names = Encoding.UTF8.GetString(output.Output.Span);

        if (!LabelNameLines.IsMatch(names))
        {
            this.Warn(context.Command + " discovery github-response-names printed an answer the shell cannot read");

            return null;
        }

        return names;
    }

    public string? QueuedItems(WorkContext context, string itemsJson)
    {
        byte[] toolPath = Bytes(context.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
            context.Command,
            "discovery",
            "queued-items",
            "--repo",
            context.Repository
        );
        ReadOnlyMemory<byte> toolInput = Bytes(itemsJson);
        ChildOutput output = ToolProcess.ReadFromInput(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0,
            input: toolInput
        );
        int status = Status(output);
        string cannot = " - cannot read the queue for " + context.Repository;

        if (status != 0)
        {
            this.Warn(context.Command + " discovery queued-items failed (exit " + Number(status) + ")" + cannot);

            return null;
        }

        string answer = Text(output.Output.Span);

        if (answer.Length == 0 || QueuedLines.IsMatch(answer))
        {
            return answer;
        }

        this.Warn(context.Command + " discovery queued-items printed an answer the shell cannot read" + cannot);

        return null;
    }

    public string? UnaddressedComments(WorkContext context, WorkUnaddressedQuery query)
    {
        List<string> files = [];

        try
        {
            files.Add(TemporaryFile(query.TrustedLogins));
            files.Add(TemporaryFile(query.ReviewComments));
            files.Add(TemporaryFile(query.IssueComments));
            byte[] toolPath = Bytes(context.Command);
            IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
            IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
                context.Command,
                "predicate",
                "pr-unaddressed-trusted-comments",
                "--trusted-file",
                files[0],
                "--review-comments-file",
                files[1],
                "--issue-comments-file",
                files[2],
                "--exclude-login",
                query.ExcludeLogin,
                "--last-seen",
                query.LastSeen,
                "--per-comment-max",
                query.PerCommentMax
            );
            ReadOnlyMemory<byte> toolInput = Bytes(query.PullRequestJson);
            ChildOutput output = ToolProcess.ReadFromInput(
                path: toolPath,
                arguments: toolArguments,
                environment: toolEnvironment,
                blockedSignals: 0,
                input: toolInput
            );

            return output is { Started: true, Status: 0 } ? Text(output.Output.Span) : null;
        }
        catch (IOException)
        {
            return null;
        }
        finally
        {
            foreach (string file in files)
            {
                RemoveQuietly(file);
            }
        }
    }

    public string? Prompt(WorkContext context, string kind, IReadOnlyList<string> records)
    {
        StringBuilder input = new();

        foreach (string record in records)
        {
            input.Append(record).Append('\0');
        }

        byte[] toolPath = Bytes(context.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(context.Command, "prompt", kind);
        ReadOnlyMemory<byte> toolInput = Bytes(input.ToString());
        ChildOutput output = ToolProcess.ReadFromInput(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0,
            input: toolInput
        );
        int status = Status(output);

        if (status == 0)
        {
            return Text(output.Output.Span);
        }

        this.Warn(
            context.Command + " prompt " + kind + " failed (exit " + Number(status) + "); the prompt was not built"
        );

        return null;
    }

    // mktemp --suffix=.json holding the content, as _predicate_with_orchestrator_cmd wrote each --*-file
    private static string TemporaryFile(string content)
    {
        string path = Path.Combine(path1: Path.GetTempPath(), path2: "tmp." + Path.GetRandomFileName() + ".json");
        using SafeFileHandle handle = File.OpenHandle(
            path: path,
            mode: FileMode.CreateNew,
            access: FileAccess.Write,
            share: FileShare.None,
            options: FileOptions.None,
            preallocationSize: 0
        );
        File.SetUnixFileMode(fileHandle: handle, mode: UnixFileMode.UserRead | UnixFileMode.UserWrite);
        RandomAccess.Write(handle: handle, buffer: Bytes(content), fileOffset: 0);

        return path;
    }

    private static void RemoveQuietly(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
            // a temporary file left behind is only litter
        }
    }

    // The tool's github-api pr view --json <fields>, its errors thrown away; null when it failed
    private static string? PullRequestFields(WorkContext context, string number, string fields)
    {
        byte[] toolPath = Bytes(context.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = McpEnvironment(context);
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
            context.Command,
            "github-api",
            "pr",
            "view",
            number,
            "--repo",
            context.Repository,
            "--json",
            fields
        );
        ChildOutput output = ToolProcess.Capture(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0
        );

        return output is { Started: true, Status: 0 } ? Text(output.Output.Span) : null;
    }

    // A read tried the given number of times, sleep <delay> between tries as bash slept
    private async ValueTask<string?> RetriedAsync(
        WorkRetry retry,
        Func<string?> read,
        CancellationToken cancellationToken
    )
    {
        for (int attempt = 1; attempt <= retry.Attempts; ++attempt)
        {
            string? result = read();

            if (result is not null)
            {
                return result;
            }

            if (attempt < retry.Attempts)
            {
                await this.PauseAsync(seconds: retry.DelaySeconds, cancellationToken: cancellationToken);
            }
        }

        return null;
    }

    // The tool with the cfwf MCP URL assigned, stdin /dev/null and stderr this process's: its status and what $(...)
    // kept
    private static (int Status, string Text) ReadWithMcp(WorkContext context, IReadOnlyList<string> arguments)
    {
        ChildOutput output = ToolProcess.Read(
            path: Bytes(context.Command),
            arguments: Words([context.Command, .. arguments]),
            environment: McpEnvironment(context),
            blockedSignals: 0
        );

        return (Status(output), Text(output.Output.Span));
    }

    // The tool's github-api command; a tool that did not start is no answer, as gh not found was
    private static int GitHubCli(WorkContext context, IReadOnlyList<string> arguments, bool discardOutput)
    {
        return ToolProcess.Run(
            path: Bytes(context.Command),
            arguments: Words([context.Command, "github-api", .. arguments]),
            environment: McpEnvironment(context),
            discardOutput: discardOutput,
            blockedSignals: 0
        );
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> McpEnvironment(WorkContext context)
    {
        return ChildEnvironment.WithTemporaryAssignment(
            environment: ProcessEnvironment.ReadOwn(),
            name: MCP_URL_VARIABLE,
            value: Bytes(context.McpEndpoint)
        );
    }

    private static byte[]? FindOnPath(string name)
    {
        string search = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string[] directories = search.Length == 0 ? [] : search.Split(':');
        string? found = directories
            .Select(directory => Path.Combine(path1: directory.Length == 0 ? "." : directory, path2: name))
            .FirstOrDefault(IsExecutable);

        return found is null ? null : Bytes(found);
    }

    private static bool IsExecutable(string candidate)
    {
        return File.Exists(candidate) && File.GetUnixFileMode(candidate).HasFlag(UnixFileMode.UserExecute);
    }

    private ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        return LocalSteps.PauseAsync(seconds: seconds, timeProvider: this._time, cancellationToken: cancellationToken);
    }

    // lib/github's _LABEL_NAMES_PATTERN: lines with no control characters, each ended by a newline
    [GeneratedRegex(
        pattern: "^([^\\p{Cc}]*\\n)*$",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex LabelNameLines { get; }

    // queued_items_in_repo's answer: "<type><tab><number><tab><on hold>" lines
    [GeneratedRegex(
        pattern: "^[^\\t\\n]*\\t[^\\t\\n]*\\t[^\\t\\n]*(\\n[^\\t\\n]*\\t[^\\t\\n]*\\t[^\\t\\n]*)*$",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex QueuedLines { get; }
}
