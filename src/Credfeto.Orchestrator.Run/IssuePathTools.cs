using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// IssuePath's reads and writes (slices 125 and 126 of 128 of #252): the tool's own git, state, github, discovery,
// discord and predicate commands and gh, run with the arguments, standard files and environment lib/git, lib/state,
// lib/github and lib/github-status gave them (this process's environment is the one oneshot exported to it, the cfwf
// MCP URL assigned for the GitHub reads), the saved fingerprint read from its file, and lib/core's info and warn lines
[SupportedOSPlatform("linux")]
public sealed partial class IssuePathTools : IIssuePathTools
{
    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    private const int MAX_DISPLAY_LENGTH = 900;

    // The statuses a lib/git write or read takes as git's answer
    private static readonly int[] GitAnswers = [0, 1, 128, 129];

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

    public bool HasGitDirectory(IssuePathRequest request)
    {
        string gitDirectory = Path.Combine(path1: request.CheckoutDirectory, path2: ".git");

        return Directory.Exists(gitDirectory);
    }

    public string? CurrentBranch(IssuePathRequest request)
    {
        // checkout_current_branch 2> /dev/null: its warning is hidden too
        ChildOutput output = ToolQuietly(
            request: request,
            arguments: ["git", "current-branch", "--repo", request.CheckoutDirectory]
        );

        return output is { Started: true, Status: 0 } ? Text(output.Output.Span) : null;
    }

    public string? StaleIssueBranch(IssuePathRequest request)
    {
        ChildOutput output = ToolQuietly(
            request: request,
            arguments:
            [
                "git",
                "stale-issue-branch",
                "--repo",
                request.CheckoutDirectory,
                "--issue",
                request.Number,
                "--ctype",
                request.CharacterType,
                "--collate",
                request.Collation,
            ]
        );

        return output is { Started: true, Status: 0 } ? Text(output.Output.Span) : null;
    }

    public int? OpenPullRequestCount(IssuePathRequest request, string branch)
    {
        (int status, string text) = GitHubRead(
            request: request,
            arguments: ["open-pr-count", "--repo", request.Repository, "--head", branch]
        );

        return status == 0 && Digits.IsMatch(text) && text.Length < 10
            ? int.Parse(s: text, provider: CultureInfo.InvariantCulture)
            : null;
    }

    public bool FetchPrune(IssuePathRequest request)
    {
        return this.GitWrite(
            request: request,
            arguments: ["fetch-prune", "--repo", request.CheckoutDirectory, "--hide-errors"],
            what: "the fetch"
        );
    }

    public int? OriginBranchExists(IssuePathRequest request, string branch)
    {
        return this.GitAnswer(
            request: request,
            arguments: ["origin-branch-exists", "--repo", request.CheckoutDirectory, "--branch", branch]
        )?.Status;
    }

    public string? PorcelainStatus(IssuePathRequest request)
    {
        return
            this.GitAnswer(request: request, arguments: ["porcelain-status", "--repo", request.CheckoutDirectory])
                is (0, { } changes)
            ? changes
            : null;
    }

    public bool ForceCheckoutMain(IssuePathRequest request)
    {
        return this.GitWrite(
            request: request,
            arguments: ["checkout-branch", "--repo", request.CheckoutDirectory, "--branch", "main", "--force"],
            what: "the checkout"
        );
    }

    public bool RebaseOntoOriginMain(IssuePathRequest request)
    {
        return this.GitWrite(
            request: request,
            arguments: ["rebase-onto", "--repo", request.CheckoutDirectory, "--upstream", "origin/main"],
            what: "the rebase"
        );
    }

    public (int Total, int Idle)? InvocationCounts(IssuePathRequest request)
    {
        (int status, string output) = this.StateRead(
            request: request,
            query: "invocations",
            more: ["--ctype", request.CharacterType, "--collate", request.Collation]
        );

        string[] parts = output.Split(' ');

        return status == 0 && parts.Length == 2 && Count(parts[0]) is { } total && Count(parts[1]) is { } idle
            ? (total, idle)
            : null;
    }

    public bool? Marked(IssuePathRequest request, string kind)
    {
        (int status, _) = this.StateRead(request: request, query: "marker", more: ["--kind", kind]);

        return status switch
        {
            0 => true,
            1 => false,
            _ => null,
        };
    }

    public bool Mark(IssuePathRequest request, string kind)
    {
        return this.StateWrite(request: request, command: "mark", kind: kind);
    }

    public bool Clear(IssuePathRequest request, string kind)
    {
        return this.StateWrite(request: request, command: "clear", kind: kind);
    }

    public string SavedFingerprint(IssuePathRequest request)
    {
        string fileName = "Issue_" + request.Number + ".fingerprint";
        string path = Path.Combine(path1: request.SessionDirectory, path2: fileName);

        try
        {
            if (!File.Exists(path))
            {
                return string.Empty;
            }

            byte[] content = File.ReadAllBytes(path);

            return Text(content);
        }
        catch (IOException)
        {
            return string.Empty;
        }
        catch (UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    public string LastDiagnostic(IssuePathRequest request)
    {
        (int status, string output) = this.StateRead(request: request, query: "last-diagnostic", more: []);

        return status is 0 or 1 ? output : string.Empty;
    }

    public string? Truncate(IssuePathRequest request, string text)
    {
        byte[] command = Bytes(request.Command);
        string maxLength = MAX_DISPLAY_LENGTH.ToString(CultureInfo.InvariantCulture);
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = Words(
            request.Command,
            "discord",
            "truncate",
            "--max-length",
            maxLength
        );
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ProcessEnvironment.ReadOwn();
        byte[] input = Bytes(text + "\n");
        ChildOutput output = ChildProcess.ReadFromInputQuietly(
            path: command,
            arguments: arguments,
            environment: environment,
            blockedSignals: 0,
            input: input
        );

        return output is { Started: true, Status: 0 } ? Text(output.Output.Span) : null;
    }

    public void AddBlockedLabel(IssuePathRequest request)
    {
        GitHubCli(arguments: ["issue", "edit", request.Number, "--repo", request.Repository, "--add-label", "Blocked"]);
    }

    public bool BlockedLabelIsLive(IssuePathRequest request)
    {
        return HasLine(lines: LiveBlockedAnswers(request), line: "true");
    }

    private static bool HasLine(string[] lines, string line)
    {
        return Array.Exists(array: lines, match: candidate => StringComparer.Ordinal.Equals(x: candidate, y: line));
    }

    // The lines of _live_item_blocked_label_status for the Issue: gh's answer of whether its labels hold Blocked, none
    // when gh could not be started
    private static string[] LiveBlockedAnswers(IssuePathRequest request)
    {
        byte[]? gh = FindOnPath("gh");

        if (gh is null)
        {
            return [];
        }

        IReadOnlyList<ReadOnlyMemory<byte>> arguments = Words(
            "gh",
            "issue",
            "view",
            request.Number,
            "--repo",
            request.Repository,
            "--json",
            "labels",
            "--jq",
            "[.labels[].name] | index(\"Blocked\") != null"
        );
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ProcessEnvironment.ReadOwn();
        ChildOutput output = ChildProcess.Capture(
            path: gh,
            arguments: arguments,
            environment: environment,
            blockedSignals: 0
        );

        return output.Started ? Text(output.Output.Span).Split('\n') : [];
    }

    public void CreateBlockedLabel(IssuePathRequest request)
    {
        GitHubCli(
            arguments:
            [
                "label",
                "create",
                "Blocked",
                "--repo",
                request.Repository,
                "--color",
                "d73a4a",
                "--description",
                "Needs human attention",
            ]
        );
    }

    public void Comment(IssuePathRequest request, string body)
    {
        byte[]? gh = FindOnPath("gh");

        if (gh is not null)
        {
            IReadOnlyList<ReadOnlyMemory<byte>> arguments = Words(
                "gh",
                "issue",
                "comment",
                request.Number,
                "--repo",
                request.Repository,
                "--body",
                body
            );
            IReadOnlyList<ReadOnlyMemory<byte>> environment = ProcessEnvironment.ReadOwn();
            _ = ChildProcess.Run(
                path: gh,
                arguments: arguments,
                environment: environment,
                discardOutput: false,
                blockedSignals: 0
            );
        }
    }

    // A gh command with its stdout and stderr thrown away; gh not found is no answer, as bash's not-found message
    // went to the same /dev/null
    private static void GitHubCli(IReadOnlyList<string> arguments)
    {
        byte[]? gh = FindOnPath("gh");

        if (gh is not null)
        {
            _ = ChildProcess.Run(
                path: gh,
                arguments: Words(["gh", .. arguments]),
                environment: ProcessEnvironment.ReadOwn(),
                discardOutput: true,
                blockedSignals: 0
            );
        }
    }

    private static byte[]? FindOnPath(string name)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");

        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (string directory in path.Split(':'))
        {
            string folder = directory.Length == 0 ? "." : directory;
            string candidate = Path.Combine(path1: folder, path2: name);

            if (File.Exists(candidate) && File.GetUnixFileMode(candidate).HasFlag(UnixFileMode.UserExecute))
            {
                return Bytes(candidate);
            }
        }

        return null;
    }

    // sleep <seconds>, as fetch_pr_commit_authors_json slept between tries: the command, not a delay of the tool's own
    private static void Pause(int seconds)
    {
        byte[]? sleep = seconds > 0 ? FindOnPath("sleep") : null;

        if (sleep is not null)
        {
            string delay = seconds.ToString(CultureInfo.InvariantCulture);
            IReadOnlyList<ReadOnlyMemory<byte>> arguments = Words("sleep", delay);
            IReadOnlyList<ReadOnlyMemory<byte>> environment = ProcessEnvironment.ReadOwn();
            _ = ChildProcess.RunAsIs(path: sleep, arguments: arguments, environment: environment, blockedSignals: 0);
        }
    }

    private static int? Count(string text)
    {
        return int.TryParse(
            s: text,
            style: NumberStyles.None,
            provider: CultureInfo.InvariantCulture,
            result: out int count
        )
            ? count
            : null;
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

    [GeneratedRegex(pattern: "^[0-9]+$", options: RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Digits { get; }
}
