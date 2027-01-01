using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The Work block steps' reads and writes (slice 127 of 128 of #252): the tool's own git, state, github, discovery,
// predicate, discord and prompt commands, gh and git, run with the arguments, standard files and environment lib/git,
// lib/state, lib/github, lib/github-health and lib/prompts gave them (this process's environment is the one oneshot
// exported to it, the cfwf MCP URL assigned for the GitHub reads), the files bash's tests and redirections read and
// wrote, and lib/core's info and warn lines
[SupportedOSPlatform("linux")]
public sealed partial class WorkTools : IWorkTools
{
    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    // The statuses a lib/git write or read takes as git's answer
    private static readonly int[] GitAnswers = [0, 1, 128, 129];

    private readonly TimeProvider _time;

    public WorkTools(TimeProvider time)
    {
        this._time = time;
    }

    public void Info(string message)
    {
        byte[] line = BashLog.InfoLine(message: Bytes(message), terminal: Terminal.Is(Terminal.OUTPUT));
        _ = PullRequestReadTools.WriteAll(descriptor: Terminal.OUTPUT, bytes: line);
    }

    public void Warn(string message)
    {
        byte[] line = BashLog.WarnLine(message: Bytes(message), terminal: Terminal.Is(Terminal.ERROR));
        _ = PullRequestReadTools.WriteAll(descriptor: Terminal.ERROR, bytes: line);
    }

    public DateTimeOffset Now()
    {
        return this._time.GetUtcNow();
    }

    public bool IsDirectory(string path)
    {
        return Directory.Exists(path);
    }

    public bool IsFile(string path)
    {
        return File.Exists(path);
    }

    public bool Exists(string path)
    {
        return File.Exists(path) || Directory.Exists(path);
    }

    public string? ReadFile(string path)
    {
        try
        {
            return File.ReadAllText(path: path, encoding: Encoding.UTF8);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void RemoveFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // rm -f's failure is ignored, as bash's 2>/dev/null || true did
        }
        catch (UnauthorizedAccessException)
        {
            // as above
        }
    }

    public string? WriteFile(string directory, string path, string content)
    {
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "Failed to create session directory: " + directory;
        }

        try
        {
            File.WriteAllText(path: path, contents: content, encoding: new UTF8Encoding(false));

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "Failed to write fingerprint file: " + path;
        }
    }

    public bool TracksContainerFiles(WorkContext context)
    {
        ChildOutput? output = Git(
            arguments:
            [
                "-C",
                context.CheckoutDirectory,
                "ls-files",
                "--",
                ":(glob)**/Dockerfile*",
                ":(glob)**/Containerfile*",
            ]
        );

        return output is { Started: true, Status: 0 } listed && Text(listed.Output.Span).Length > 0;
    }

    public string? OpenIncident(WorkContext context, WorkIncidentQuery query)
    {
        List<string> arguments = ["discovery", "github-incident", "--url", query.StatusEndpoint];

        foreach (string component in query.Components)
        {
            arguments.AddRange(["--component", component]);
        }

        foreach (string impact in query.SeriousImpacts)
        {
            arguments.AddRange(["--serious-impact", impact]);
        }

        foreach (string outage in query.OutageStatuses)
        {
            arguments.AddRange(["--outage-status", outage]);
        }

        (int status, string text) = ReadWithMcp(context: context, arguments: arguments);

        return status == 0 && text.Length > 0 ? text : null;
    }

    public string? ClosingIssueLabels(WorkContext context)
    {
        (int status, string text) = ReadWithMcp(
            context: context,
            arguments: ["github", "closing-issue-labels", "--repo", context.Repository, "--pr", context.Number]
        );

        return status == 0 ? text : null;
    }

    public void AddLabel(WorkContext context, string label)
    {
        _ = GitHubCli(
            context: context,
            arguments: ["pr", "edit", context.Number, "--repo", context.Repository, "--add-label", label],
            discardOutput: false
        );
    }

    public string? OpenPullRequestsOnHead(WorkContext context, string branch)
    {
        (int status, string text) = ReadWithMcp(
            context: context,
            arguments: ["github", "open-prs", "--repo", context.Repository, "--head", branch]
        );

        return status == 0 ? text : null;
    }

    public string? OpenPullRequestCount(WorkContext context, string branch)
    {
        (int status, string text) = ReadWithMcp(
            context: context,
            arguments: ["github", "open-pr-count", "--repo", context.Repository, "--head", branch]
        );

        return status == 0 ? text : null;
    }

    public string? TrustedLogins(WorkContext context, WorkTrustedQuery query)
    {
        List<string> arguments =
        [
            "discovery",
            "trusted-logins",
            "--repo",
            context.Repository,
            "--owner",
            context.Owner,
            "--whitelist",
            query.Whitelist,
            "--creator",
            query.Creator,
        ];

        if (query.Apps.Length > 0)
        {
            arguments.AddRange(["--apps", query.Apps]);
        }

        arguments.AddRange([
            "--attempts",
            Number(query.Retry.Attempts),
            "--delay-secs",
            Number(query.Retry.DelaySeconds),
        ]);
        (int status, string text) = ReadWithMcp(context: context, arguments: arguments);

        return status == 0 && text.Length > 0 ? text : null;
    }

    public ValueTask<string?> ReviewCommentsAsync(
        WorkContext context,
        WorkRetry retry,
        CancellationToken cancellationToken
    )
    {
        return this.RetriedAsync(retry: retry, cancellationToken: cancellationToken, read: () =>
            ReadWithMcp(
                context: context,
                arguments: ["github", "pr-review-comments", "--repo", context.Repository, "--pr", context.Number]
            )
                is (0, { } comments)
                ? comments
                : null
        );
    }

    public ValueTask<string?> PullRequestJsonAsync(
        WorkContext context,
        WorkRetry retry,
        CancellationToken cancellationToken
    )
    {
        return this.RetriedAsync(retry: retry, cancellationToken: cancellationToken, read: () =>
            PullRequestFields(context: context, number: context.Number, fields: PULL_REQUEST_FIELDS)
        );
    }

    public async ValueTask<bool?> PullRequestBlockedAsync(
        WorkContext context,
        string number,
        WorkRetry retry,
        CancellationToken cancellationToken
    )
    {
        string? labels = await this.RetriedAsync(retry: retry, cancellationToken: cancellationToken, read: () =>
            PullRequestFields(context: context, number: number, fields: "labels")
        );

        if (labels is null)
        {
            return null;
        }

        byte[] toolPath = Bytes(context.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
            context.Command,
            "predicate",
            "labels-include-blocked"
        );
        ReadOnlyMemory<byte> toolInput = Bytes(labels);
        ChildOutput output = ToolProcess.ReadFromInputQuietly(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0,
            input: toolInput
        );

        return output is { Started: true, Status: 0 };
    }

    public string? Truncate(WorkContext context, string text)
    {
        byte[] toolPath = Bytes(context.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
            context.Command,
            "discord",
            "truncate",
            "--max-length",
            "900"
        );
        ReadOnlyMemory<byte> toolInput = Bytes(text + "\n");
        ChildOutput output = ToolProcess.ReadFromInputQuietly(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0,
            input: toolInput
        );

        return output is { Started: true, Status: 0 } ? Text(output.Output.Span) : null;
    }

    private static string Number(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Words(params IReadOnlyList<string> words)
    {
        List<ReadOnlyMemory<byte>> bytes = [];

        foreach (string word in words)
        {
            bytes.Add(Bytes(word));
        }

        return bytes;
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    // As $(...) keeps output: NUL bytes and trailing newlines dropped
    private static string Text(ReadOnlySpan<byte> output)
    {
        return Encoding.UTF8.GetString(CommandSubstitution.Text(output));
    }
}
