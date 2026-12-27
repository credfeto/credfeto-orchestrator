using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// How IssuePathTools runs the tool's commands (slice 126 of 128 of #252): as lib/git's _git_tool_answers and
// _git_tool_did, lib/state's _state_tool_read and _state_tool_write, lib/github's _github_read_with_orchestrator_cmd,
// and find_human_taken_over_pr_for_issue's reads, with their warnings
public sealed partial class IssuePathTools
{
    public string? StandOffCandidates(IssuePathRequest request)
    {
        (int listed, string pullRequests) = GitHubRead(
            request: request,
            arguments: ["open-prs-closing-issues", "--repo", request.Repository]
        );

        if (listed != 0)
        {
            return null;
        }

        byte[] command = Bytes(request.Command);
        byte[] input = Bytes(pullRequests);
        IReadOnlyList<ReadOnlyMemory<byte>> environment = WithMcp(request);
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = Words(
            request.Command,
            "discovery",
            "standoff-candidates",
            "--issue",
            request.Number,
            "--trusted",
            request.TrustedLogins,
            "--me",
            request.Me,
            "--creator",
            request.Creator
        );
        ChildOutput output = ChildProcess.ReadFromInput(
            path: command,
            arguments: arguments,
            environment: environment,
            blockedSignals: 0,
            input: input
        );
        string cannotTell = " - cannot tell which pull requests may own Issue #" + request.Number;

        if (!output.Started || output.Status != 0)
        {
            string exit = Status(output).ToString(CultureInfo.InvariantCulture);
            string failed = request.Command + " discovery standoff-candidates failed (exit " + exit + ")" + cannotTell;
            this.Warn(failed);

            return null;
        }

        string answer = Text(output.Output.Span);

        if (answer.Length == 0 || Numbers.IsMatch(answer))
        {
            return answer;
        }

        string unreadable =
            request.Command + " discovery standoff-candidates printed an answer the shell cannot read" + cannotTell;
        this.Warn(unreadable);

        return null;
    }

    public bool? HasBotAuthoredCommit(IssuePathRequest request, string number)
    {
        string? commits = CommitAuthors(request: request, number: number);

        if (commits is null)
        {
            return null;
        }

        byte[] command = Bytes(request.Command);
        byte[] input = Bytes(commits);
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = Words(
            request.Command,
            "predicate",
            "commits-have-author-identity",
            "--me",
            request.Me,
            "--email",
            request.GitEmail
        );
        ChildOutput output = ChildProcess.ReadFromInputQuietly(
            path: command,
            arguments: arguments,
            environment: environment,
            blockedSignals: 0,
            input: input
        );

        return output is { Started: true, Status: 0 }
            || this.HandedToBot(request: request, number: number, command: command, input: input);
    }

    // pr_has_bot_authored_commit's second signal (#1745): the pull request is assigned to the bot and to no trusted
    // human, as the tool's predicate pr-handed-to-bot reads the same commit authors' read, which carries the assignees
    private bool HandedToBot(IssuePathRequest request, string number, byte[] command, byte[] input)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = Words(
            request.Command,
            "predicate",
            "pr-handed-to-bot",
            "--me",
            request.Me,
            "--creator",
            request.Creator,
            "--trusted",
            request.TrustedLogins
        );
        ChildOutput output = ChildProcess.ReadFromInputQuietly(
            path: command,
            arguments: arguments,
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0,
            input: input
        );

        if (output is not { Started: true, Status: 0 })
        {
            return false;
        }

        string adopted =
            "PR #"
            + number
            + " in "
            + request.Repository
            + ": assigned to the bot and to no trusted human - treating as bot-driven (adopted through assignment)";
        this.Info(adopted);

        return true;
    }

    // fetch_pr_commit_authors_json: the read tried the given number of times, the delay between tries
    private static string? CommitAuthors(IssuePathRequest request, string number)
    {
        for (int attempt = 1; attempt <= request.FetchAttempts; ++attempt)
        {
            (int status, string commits) = GitHubRead(
                request: request,
                arguments: ["pr-commit-authors", "--repo", request.Repository, "--pr", number]
            );

            if (status == 0)
            {
                return commits;
            }

            if (attempt < request.FetchAttempts)
            {
                Pause(request.FetchDelaySeconds);
            }
        }

        return null;
    }

    // _github_read_with_orchestrator_cmd: the MCP URL assigned, stdin /dev/null, stderr this process's
    private static (int Status, string Text) GitHubRead(IssuePathRequest request, IReadOnlyList<string> arguments)
    {
        ChildOutput output = ChildProcess.Read(
            path: Bytes(request.Command),
            arguments: Words([request.Command, "github", .. arguments]),
            environment: WithMcp(request),
            blockedSignals: 0
        );

        return (Status(output), Text(output.Output.Span));
    }

    // _git_tool_answers quiet: git's answer (0, 1, 128 or 129) and what it printed; null, with a warning, for none
    private (int Status, string Text)? GitAnswer(IssuePathRequest request, IReadOnlyList<string> arguments)
    {
        ChildOutput output = ToolQuietly(request: request, arguments: ["git", .. arguments]);
        int status = Status(output);

        if (Array.IndexOf(array: GitAnswers, value: status) >= 0)
        {
            return (status, Text(output.Output.Span));
        }

        string exit = status.ToString(CultureInfo.InvariantCulture);
        string unreadable =
            request.Command + " git " + arguments[0] + " gave no answer (exit " + exit + "); treating it as unreadable";
        this.Warn(unreadable);

        return null;
    }

    // _git_tool_did: whether git succeeded; a status that is not git's answer warns that the write was not done
    private bool GitWrite(IssuePathRequest request, IReadOnlyList<string> arguments, string what)
    {
        int status = FromNull(request: request, arguments: ["git", .. arguments]);

        if (Array.IndexOf(array: GitAnswers, value: status) < 0)
        {
            string exit = status.ToString(CultureInfo.InvariantCulture);
            string failed =
                request.Command + " git " + arguments[0] + " failed (exit " + exit + "); " + what + " not done";
            this.Warn(failed);
        }

        return status == 0;
    }

    // _state_tool_read for the Issue: the tool's status and what $(...) kept; a status other than 0 or 1 warns
    private (int Status, string Text) StateRead(IssuePathRequest request, string query, IReadOnlyList<string> more)
    {
        ChildOutput output = ChildProcess.Read(
            path: Bytes(request.Command),
            arguments: Words([
                request.Command,
                "state",
                query,
                "--session-dir",
                request.SessionDirectory,
                "--type",
                "Issue",
                "--id",
                request.Number,
                .. more,
            ]),
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0
        );
        int status = Status(output);

        if (status is not (0 or 1))
        {
            string exit = status.ToString(CultureInfo.InvariantCulture);
            string failed =
                request.Command + " state " + query + " failed (exit " + exit + "); taking its answer as unknown";
            this.Warn(failed);
        }

        return (status, Text(output.Output.Span));
    }

    // _state_tool_marked and _state_tool_cleared for the Issue: whether the tool made the change, a warning when not
    private bool StateWrite(IssuePathRequest request, string command, string kind)
    {
        int status = FromNull(
            request: request,
            arguments:
            [
                "state",
                command,
                "--session-dir",
                request.SessionDirectory,
                "--type",
                "Issue",
                "--id",
                request.Number,
                "--kind",
                kind,
            ]
        );

        if (status == 0)
        {
            return true;
        }

        string exit = status.ToString(CultureInfo.InvariantCulture);
        string failed =
            request.Command + " state " + command + " failed (exit " + exit + "); taking the state change as not made";
        this.Warn(failed);

        return false;
    }

    // The tool, stdin and stderr /dev/null, its stdout read
    private static ChildOutput ToolQuietly(IssuePathRequest request, IReadOnlyList<string> arguments)
    {
        return ChildProcess.ReadQuietly(
            path: Bytes(request.Command),
            arguments: Words([request.Command, .. arguments]),
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0
        );
    }

    // The tool with stdin /dev/null, stdout and stderr this process's: its status
    private static int FromNull(IssuePathRequest request, IReadOnlyList<string> arguments)
    {
        return ChildProcess.RunFromNull(
            path: Bytes(request.Command),
            arguments: Words([request.Command, .. arguments]),
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0
        );
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> WithMcp(IssuePathRequest request)
    {
        return ChildEnvironment.WithTemporaryAssignment(
            environment: ProcessEnvironment.ReadOwn(),
            name: MCP_URL_VARIABLE,
            value: Encoding.UTF8.GetBytes(request.McpEndpoint)
        );
    }

    // The stand-off candidates' answer: pull request numbers one per line
    [GeneratedRegex(
        pattern: "^[0-9]+(\n[0-9]+)*$",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Numbers { get; }

    // The status bash gave the command: 127 for one that could not be started
    private static int Status(ChildOutput output)
    {
        return output.Started ? output.Status : RestRun.NotFound;
    }
}
