using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Config;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// The pivot's Issue steps and the login lookup (slice 127 of 128 of #252): the tool's github, discovery and state
// commands and gh as lib/github, lib/fingerprints and lib/state ran them, the Issue's markers, counters and fingerprint
// through IssuePathTools and IssuePath as the Issue path reads them
public sealed partial class PullRequestPathSteps
{
    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    public async ValueTask<byte[]?> ResolveLoginAsync(
        PullRequestPathRequest request,
        CancellationToken cancellationToken
    )
    {
        _ = PullRequestRead.Plain(text: request.UserAttempts.Span, value: out int attempts);
        _ = PullRequestRead.Plain(text: request.UserDelay.Span, value: out int delay);

        for (int attempt = 1; attempt <= attempts; ++attempt)
        {
            ChildOutput output = this.Tool(request: request, arguments: ["github", "whoami"]);
            byte[] login = CommandSubstitution.Text(output.Output.Span);

            if (output is { Started: true, Status: 0 } && login.Length > 0)
            {
                return login;
            }

            if (attempt < attempts)
            {
                await this.PauseAsync(seconds: delay, cancellationToken: cancellationToken);
            }
        }

        this.Warn("Failed to determine current GitHub user after " + Text(request.UserAttempts) + " attempt(s)");

        return null;
    }

    public string? OwnOpenPullRequest(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
    {
        ChildOutput output = this.Tool(
            request: request,
            arguments:
            [
                "github",
                "own-open-prs",
                "--repo",
                Text(request.Repository),
                "--me",
                Text(login),
                "--creator",
                Text(request.Creator),
                "--include-blocked",
                "true",
            ]
        );

        return output is { Started: true, Status: 0 }
            ? Encoding.UTF8.GetString(CommandSubstitution.Text(output.Output.Span))
            : null;
    }

    public async ValueTask<byte[]?> FetchIssueAsync(PullRequestPathRequest request, CancellationToken cancellationToken)
    {
        _ = PullRequestRead.Plain(text: request.FetchAttempts.Span, value: out int attempts);
        _ = PullRequestRead.Plain(text: request.FetchDelay.Span, value: out int delay);
        for (int attempt = 1; attempt <= attempts; ++attempt)
        {
            IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = this.WithMcp(request);
            IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
                Text(request.Command),
                "github-api",
                "issue",
                "view",
                request.NumberText,
                "--repo",
                Text(request.RepositoryFull),
                "--json",
                "title,body,state,labels,comments,assignees,milestone"
            );
            ChildOutput output = ToolProcess.Capture(
                path: request.Command.Span,
                arguments: toolArguments,
                environment: toolEnvironment,
                blockedSignals: 0
            );

            if (output is { Started: true, Status: 0 })
            {
                return CommandSubstitution.Text(output.Output.Span);
            }

            if (attempt < attempts)
            {
                await this.PauseAsync(seconds: delay, cancellationToken: cancellationToken);
            }
        }

        return null;
    }

    public (string State, bool Blocked)? IssueFields(PullRequestPathRequest request, ReadOnlyMemory<byte> issueJson)
    {
        string command = Text(request.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = this.WithMcp(request);
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(command, "discovery", "issue-fields");
        ReadOnlyMemory<byte> toolInput = issueJson.ToArray();
        ChildOutput output = ToolProcess.ReadFromInput(
            path: request.Command.Span,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0,
            input: toolInput
        );
        string cannot = ": cannot read the Issue's fields";

        if (!output.Started || output.Status != 0)
        {
            string exit = RestRun.Number(output.Started ? output.Status : RestRun.NotFound);
            this.Warn(command + " discovery issue-fields failed (exit " + exit + ")" + cannot);

            return null;
        }

        IReadOnlyList<byte[]> fields = PullRequestRead.Records(output.Output.Span);

        if (fields.Count != 4)
        {
            this.Warn(
                command
                    + " discovery issue-fields printed "
                    + RestRun.Number(fields.Count)
                    + " field(s), not 4"
                    + cannot
            );

            return null;
        }

        string blocked = Encoding.UTF8.GetString(fields[3]);

        if (
            !StringComparer.Ordinal.Equals(x: blocked, y: "true")
            && !StringComparer.Ordinal.Equals(x: blocked, y: "false")
        )
        {
            this.Warn(
                command
                    + " discovery issue-fields cannot tell whether the Issue carries Blocked"
                    + " (a label name only grep can judge)"
            );

            return null;
        }

        string state = Encoding.UTF8.GetString(CommandSubstitution.Text(fields[0]));

        return (state, StringComparer.Ordinal.Equals(x: blocked, y: "true"));
    }

    public bool ClosedTagged(PullRequestPathRequest request)
    {
        return File.Exists(ClosedTaggedMarker(request));
    }

    public bool MarkClosedTagged(PullRequestPathRequest request)
    {
        try
        {
            Directory.CreateDirectory(Text(request.SessionDirectory));
            using FileStream marker = new(
                path: ClosedTaggedMarker(request),
                mode: FileMode.OpenOrCreate,
                access: FileAccess.Write
            );

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    // tag_pr_closed_issue: each gh edit and the comment with its errors on /dev/null and what it prints on this
    // process's own output
    public bool TagClosedIssue(PullRequestPathRequest request, string pullRequest)
    {
        string repository = Text(request.RepositoryFull);
        string body =
            "Issue #"
            + request.NumberText
            + " was found closed while this PR is still open."
            + " Automated work has been paused pending manual investigation.";
        string[][] commands =
        [
            ["pr", "edit", pullRequest, "--repo", repository, "--add-label", "Needs Investigation"],
            ["pr", "edit", pullRequest, "--repo", repository, "--add-label", "Blocked"],
            ["pr", "edit", pullRequest, "--repo", repository, "--add-label", "On-hold"],
            ["pr", "comment", pullRequest, "--repo", repository, "--body", body],
        ];
        bool tagged = false;

        foreach (string[] command in commands)
        {
            tagged |= this.GitHubCli(request: request, arguments: command);
        }

        return tagged;
    }

    public void ForgiveIssue(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
    {
        new IssuePath(tools: this._issueTools, fingerprints: new FingerprintCalculator()).MarkCappedForForgiveness(
            IssueRequest(request: request, login: login)
        );
    }

    public string? IssueFingerprint(
        PullRequestPathRequest request,
        ReadOnlyMemory<byte> issueJson,
        ReadOnlyMemory<byte> logins
    )
    {
        IssuePathRequest issue = IssueRequest(request: request, login: request.Login) with
        {
            TrustedLogins = Text(logins),
            IssueJson = Text(issueJson),
        };

        return new IssuePath(tools: this._issueTools, fingerprints: new FingerprintCalculator()).Fingerprint(issue);
    }

    public string SavedIssueFingerprint(PullRequestPathRequest request)
    {
        return this._issueTools.SavedFingerprint(IssueRequest(request: request, login: request.Login));
    }

    // The Issue as IssuePath's request holds it
    private static IssuePathRequest IssueRequest(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
    {
        return new(
            Number: request.NumberText,
            Repository: Text(request.Repository),
            Command: Text(request.Command),
            CheckoutDirectory: Text(request.WorkDirectory),
            SessionDirectory: Text(request.SessionDirectory),
            CharacterType: Text(request.CharacterType),
            Collation: Text(request.Collation),
            SchemaVersion: Number(request.SchemaVersion),
            MaxIdle: Number(request.MaxIssueIdle),
            MaxTotal: Number(request.MaxIssueTotal),
            Me: Text(login),
            PlanApproved: request.PlanApproved,
            PlanApprovedOrLater: false,
            HasBoard: !request.ProjectId.IsEmpty,
            TrustedLogins: Text(request.CachedTrustedLogins),
            TrustedUsers: string.Empty,
            McpEndpoint: Text(request.McpUrl),
            Creator: Text(request.Creator),
            FetchAttempts: Number(request.FetchAttempts),
            FetchDelaySeconds: Number(request.FetchDelay),
            IssueJson: string.Empty
        );
    }

    private static string ClosedTaggedMarker(PullRequestPathRequest request)
    {
        return Path.Combine(
            path1: Text(request.SessionDirectory),
            path2: "Issue_" + request.NumberText + ".closed-pr-tagged"
        );
    }

    // The tool, stdin /dev/null, stderr this process's and its stdout read, the MCP URL assigned
    private ChildOutput Tool(PullRequestPathRequest request, IReadOnlyList<string> arguments)
    {
        return ToolProcess.Read(
            path: request.Command.Span,
            arguments: Words([Text(request.Command), .. arguments]),
            environment: this.WithMcp(request),
            blockedSignals: 0
        );
    }

    // gh (the tool's github-api since #2348) with its stderr on /dev/null and its stdout copied to this process's:
    // whether it exited 0
    private bool GitHubCli(PullRequestPathRequest request, IReadOnlyList<string> arguments)
    {
        ChildOutput output = ToolProcess.Capture(
            path: request.Command.Span,
            arguments: Words([Text(request.Command), "github-api", .. arguments]),
            environment: this.WithMcp(request),
            blockedSignals: 0
        );
        _ = PullRequestReadTools.WriteAll(descriptor: Terminal.OUTPUT, bytes: output.Output.ToArray());

        return output is { Started: true, Status: 0 };
    }

    // sleep <seconds> between two tries, as bash slept
    private ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        return LocalSteps.PauseAsync(seconds: seconds, timeProvider: this._time, cancellationToken: cancellationToken);
    }

    private IReadOnlyList<ReadOnlyMemory<byte>> WithMcp(PullRequestPathRequest request)
    {
        return ChildEnvironment.WithTemporaryAssignment(
            environment: this._environment,
            name: MCP_URL_VARIABLE,
            value: request.McpUrl.Span
        );
    }

    private static int Number(ReadOnlyMemory<byte> value)
    {
        return PullRequestRead.Plain(text: value.Span, value: out int number) ? number : 0;
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Words(params IReadOnlyList<string> words)
    {
        return [.. words.Select(static word => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(word))];
    }
}
