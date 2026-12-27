using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// IssuePath's reads (slice 125 of 128 of #252): the tool's own git and state reads, run as bash's lib/git and lib/state
// ran them (the tool bash runs, stdin and stderr /dev/null, this process's environment and the signal mask bash's
// children got), and the saved fingerprint read from its file
[SupportedOSPlatform("linux")]
public sealed class IssuePathTools : IIssuePathTools
{
    private readonly ulong _blockedSignals;

    public IssuePathTools(ulong blockedSignals)
    {
        this._blockedSignals = blockedSignals;
    }

    public bool HasGitDirectory(IssuePathRequest request)
    {
        string gitDirectory = Path.Combine(path1: request.CheckoutDirectory, path2: ".git");

        return Directory.Exists(gitDirectory);
    }

    public string? CurrentBranch(IssuePathRequest request)
    {
        (int status, string output) = this.Tool(
            request: request,
            arguments: ["git", "current-branch", "--repo", request.CheckoutDirectory]
        );

        return status == 0 ? output : null;
    }

    public string? StaleIssueBranch(IssuePathRequest request)
    {
        (int status, string output) = this.Tool(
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

        return status == 0 ? output : null;
    }

    public (int Total, int Idle)? InvocationCounts(IssuePathRequest request)
    {
        (int status, string output) = this.Tool(
            request: request,
            arguments:
            [
                "state",
                "invocations",
                "--session-dir",
                request.SessionDirectory,
                "--type",
                "Issue",
                "--id",
                request.Number,
                "--ctype",
                request.CharacterType,
                "--collate",
                request.Collation,
            ]
        );

        string[] parts = output.Split(' ');

        return
            status == 0
            && parts.Length == 2
            && int.TryParse(
                s: parts[0],
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int total
            )
            && int.TryParse(
                s: parts[1],
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int idle
            )
            ? (total, idle)
            : null;
    }

    public bool? PlanBlockMarked(IssuePathRequest request)
    {
        (int status, _) = this.Tool(
            request: request,
            arguments:
            [
                "state",
                "marker",
                "--session-dir",
                request.SessionDirectory,
                "--type",
                "Issue",
                "--id",
                request.Number,
                "--kind",
                "plan-block",
            ]
        );

        return status switch
        {
            0 => true,
            1 => false,
            _ => null,
        };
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

    private (int Status, string Output) Tool(IssuePathRequest request, IReadOnlyList<string> arguments)
    {
        List<ReadOnlyMemory<byte>> words = [Encoding.UTF8.GetBytes(request.Command)];

        foreach (string word in arguments)
        {
            words.Add(Encoding.UTF8.GetBytes(word));
        }

        ChildOutput output = ChildProcess.ReadQuietly(
            path: Encoding.UTF8.GetBytes(request.Command),
            arguments: words,
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: this._blockedSignals
        );

        return output.Started ? (output.Status, Text(output.Output.ToArray())) : (RestRun.NotFound, string.Empty);
    }

    // As $(...) keeps output: NUL bytes and trailing newlines dropped
    private static string Text(byte[] output)
    {
        return Encoding.UTF8.GetString(CommandSubstitution.Text(output));
    }
}
