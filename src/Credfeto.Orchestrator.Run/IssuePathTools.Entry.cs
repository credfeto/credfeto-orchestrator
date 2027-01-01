using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The entry's reads and writes (slice 127 of 128 of #252), as lib/fingerprints' fetch_issue_json, lib/github's
// read_issue_fields, issue_standoff_verdict and get_trusted_logins, lib/github-status's
// item_confirmed_not_blocked_live, lib/state's save_issue_invocation_counts and tag_pr_closed_issue, and oneshot's own
// closed-takeover marker ran them, with their warnings
public sealed partial class IssuePathTools
{
    private const string ISSUE_FIELDS = "issue-fields";

    private const string ISSUE_STANDOFF = "issue-standoff";

    private const string CLOSED_ISSUE_COMMENT =
        " was found closed while this PR is still open. Automated work has been paused pending manual investigation.";

    private static readonly string[] ClosedIssueLabels = ["Needs Investigation", "Blocked", "On-hold"];

    public async ValueTask<string?> IssueJsonAsync(IssuePathRequest request, CancellationToken cancellationToken)
    {
        for (int attempt = 1; attempt <= request.FetchAttempts; ++attempt)
        {
            string? json = GitHubQuietly(
                request: request,
                arguments:
                [
                    "issue",
                    "view",
                    request.Number,
                    "--repo",
                    request.Repository,
                    "--json",
                    "title,body,state,labels,comments,assignees,milestone",
                ]
            );

            if (json is not null)
            {
                return json;
            }

            if (attempt < request.FetchAttempts)
            {
                await this.PauseAsync(seconds: request.FetchDelaySeconds, cancellationToken: cancellationToken);
            }
        }

        return null;
    }

    public IssueFields? IssueFields(IssuePathRequest request, string issueJson)
    {
        byte[] toolPath = Bytes(request.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = WithMcp(request);
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(request.Command, "discovery", ISSUE_FIELDS);
        ReadOnlyMemory<byte> toolInput = Bytes(issueJson);
        ChildOutput output = ToolProcess.ReadFromInput(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0,
            input: toolInput
        );
        string prefix = request.Command + " discovery " + ISSUE_FIELDS;
        int status = Status(output);

        if (status != 0)
        {
            string exit = status.ToString(CultureInfo.InvariantCulture);
            this.Warn(prefix + " failed (exit " + exit + "): cannot read the Issue's fields");

            return null;
        }

        IReadOnlyList<string> fields = Records(output.Output.Span);

        if (fields.Count != 4)
        {
            string count = fields.Count.ToString(CultureInfo.InvariantCulture);
            this.Warn(prefix + " printed " + count + " field(s), not 4: cannot read the Issue's fields");

            return null;
        }

        bool? blocked = fields[3] switch
        {
            "true" => true,
            "false" => false,
            _ => null,
        };

        if (blocked is not { } carries)
        {
            this.Warn(prefix + " cannot tell whether the Issue carries Blocked (a label name only grep can judge)");

            return null;
        }

        return new(State: fields[0], Title: fields[1], Blocked: carries);
    }

    public string? IssueStandOff(IssuePathRequest request)
    {
        byte[] toolPath = Bytes(request.Command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
            request.Command,
            "discovery",
            ISSUE_STANDOFF,
            "--me",
            request.Me
        );
        ReadOnlyMemory<byte> toolInput = Bytes(request.IssueJson);
        ChildOutput output = ToolProcess.ReadFromInput(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0,
            input: toolInput
        );
        string prefix = request.Command + " discovery " + ISSUE_STANDOFF;
        const string cannotTell = " - cannot tell whether someone else holds the Issue";
        int status = Status(output);

        if (status != 0)
        {
            string exit = status.ToString(CultureInfo.InvariantCulture);
            this.Warn(prefix + " failed (exit " + exit + ")" + cannotTell);

            return null;
        }

        string answer = Encoding.UTF8.GetString(output.Output.Span);

        if (
            StringComparer.Ordinal.Equals(x: answer, y: "assigned\n")
            || StringComparer.Ordinal.Equals(x: answer, y: "none\n")
        )
        {
            return answer[..^1];
        }

        this.Warn(prefix + " printed an answer the shell cannot read" + cannotTell);

        return null;
    }

    public string? TrustedLogins(IssueEntryRequest entry)
    {
        IssuePathRequest request = entry.Path;
        List<string> arguments =
        [
            request.Command,
            "discovery",
            "trusted-logins",
            "--repo",
            request.Repository,
            "--owner",
            entry.Owner,
            "--whitelist",
            entry.Whitelist,
            "--creator",
            request.Creator,
        ];

        if (entry.TrustedApps.Length > 0)
        {
            arguments.AddRange(["--apps", entry.TrustedApps]);
        }

        arguments.AddRange([
            "--attempts",
            entry.CollaboratorAttempts.ToString(CultureInfo.InvariantCulture),
            "--delay-secs",
            entry.CollaboratorDelaySeconds.ToString(CultureInfo.InvariantCulture),
        ]);
        ChildOutput output = ToolProcess.Read(
            path: Bytes(request.Command),
            arguments: Words(arguments),
            environment: WithMcp(request),
            blockedSignals: 0
        );

        return output is { Started: true, Status: 0 } ? Text(output.Output.Span) : null;
    }

    public bool BlockedLabelIsGoneLive(IssuePathRequest request)
    {
        return HasLine(lines: LiveBlockedAnswers(request), line: "false");
    }

    public bool SaveInvocationCounts(IssuePathRequest request, int total, int idle)
    {
        int status = FromNull(
            request: request,
            arguments:
            [
                "state",
                "save-invocations",
                "--session-dir",
                request.SessionDirectory,
                "--type",
                "Issue",
                "--id",
                request.Number,
                "--total",
                total.ToString(CultureInfo.InvariantCulture),
                "--idle",
                idle.ToString(CultureInfo.InvariantCulture),
            ]
        );

        if (status == 0)
        {
            return true;
        }

        string exit = status.ToString(CultureInfo.InvariantCulture);
        this.Warn(
            request.Command + " state save-invocations failed (exit " + exit + "); taking the state change as not made"
        );

        return false;
    }

    public bool ClosedTakeoverChecked(IssuePathRequest request)
    {
        return File.Exists(ClosedTakeoverMarker(request));
    }

    public bool MarkClosedTakeoverChecked(IssuePathRequest request)
    {
        string marker = ClosedTakeoverMarker(request);

        try
        {
            _ = Directory.CreateDirectory(request.SessionDirectory);
        }
        catch (IOException)
        {
            // mkdir -p's failure is ignored, as bash's 2>/dev/null left it: the touch below says whether it worked
        }
        catch (UnauthorizedAccessException)
        {
            // As above
        }

        return Touch(marker);
    }

    public bool TagClosedIssuePullRequest(IssuePathRequest request, string number)
    {
        bool tagged = false;

        foreach (string label in ClosedIssueLabels)
        {
            tagged |=
                GitHubQuietly(
                    request: request,
                    arguments: ["pr", "edit", number, "--repo", request.Repository, "--add-label", label]
                )
                    is not null;
        }

        string body = "Issue #" + request.Number + CLOSED_ISSUE_COMMENT;
        tagged |=
            GitHubQuietly(
                request: request,
                arguments: ["pr", "comment", number, "--repo", request.Repository, "--body", body]
            )
                is not null;

        return tagged;
    }

    // $(gh <arguments> 2>/dev/null), the tool's github-api since #2348: what it printed when it exited 0, else null
    private static string? GitHubQuietly(IssuePathRequest request, IReadOnlyList<string> arguments)
    {
        ChildOutput output = ToolProcess.Capture(
            path: Bytes(request.Command),
            arguments: Words([request.Command, "github-api", .. arguments]),
            environment: WithMcp(request),
            blockedSignals: 0
        );

        return output is { Started: true, Status: 0 } ? Text(output.Output.Span) : null;
    }

    // mapfile -d '': each NUL-ended record, and what follows the last NUL when it is not empty
    private static IReadOnlyList<string> Records(ReadOnlySpan<byte> output)
    {
        List<string> records = [];
        ReadOnlySpan<byte> rest = output;

        for (int end = rest.IndexOf((byte)0); end >= 0; end = rest.IndexOf((byte)0))
        {
            records.Add(Encoding.UTF8.GetString(rest[..end]));
            rest = rest[(end + 1)..];
        }

        if (!rest.IsEmpty)
        {
            records.Add(Encoding.UTF8.GetString(rest));
        }

        return records;
    }

    private static string ClosedTakeoverMarker(IssuePathRequest request)
    {
        return Path.Combine(
            path1: request.SessionDirectory,
            path2: "Issue_" + request.Number + ".closed-takeover-checked"
        );
    }

    // touch: the file made when it is missing, its times set to now
    private static bool Touch(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                File.WriteAllBytes(path: path, bytes: []);
            }

            DateTime now = TimeProvider.System.GetUtcNow().UtcDateTime;
            File.SetLastAccessTimeUtc(path: path, lastAccessTimeUtc: now);
            File.SetLastWriteTimeUtc(path: path, lastWriteTimeUtc: now);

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
}
