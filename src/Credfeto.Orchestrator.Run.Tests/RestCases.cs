using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The request, the run's read and the take every PullRequestRest test starts from (slice 124 of ~128 of #252): pull
// request 5 of acme/r1, open, not a draft, CLEAN, its head branch feat/x at abc123, with no labels and auto-merge
// armed; the session directory /s and the state directory /st (both there and writable), the tool /opt/tool, the login
// bot
internal static class RestCases
{
    public const string JSON = "{\"number\":5}";

    public const string LOGINS = "[\"a\",\"b\"]";

    // The JSON with the required checks annotated, as the tool's predicate prints it
    public const string ANNOTATED = "{\"number\":5,\"requiredChecks\":[]}";

    public const string SESSION = "/s";

    // Where pr_field merge-state is among the read's fields
    public const int MERGE_STATE_FIELD = 2;

    // pr_field head-sha's
    public const int HEAD_SHA_FIELD = 5;

    // _PR_FIELDS_MERGE's auto-merge-unset and review-gated fields
    public const int AUTO_MERGE_UNSET_FIELD = 11;

    public const int REVIEW_GATED_FIELD = 12;

    // and the changes-requested and review-required routing fields
    public const int CHANGES_REQUESTED_FIELD = 14;

    public const int REVIEW_REQUIRED_FIELD = 15;

    public const string STATE = "/st";

    // The records HandBack is given, in order (RestState's, PullRequestRest's comment)
    public const int JSON_RECORD = 0;

    public const int REVIEW_COMMENTS_RECORD = 1;

    public const int ISSUE_COMMENTS_RECORD = 2;

    public const int REQUIRED_CHECKS_RECORD = 3;

    public const int BASE_REQUIRES_RECORD = 4;

    public const int LOOKUP_FAILED_RECORD = 5;

    public const int FINGERPRINT_RECORD = 6;

    public const int SAVED_FINGERPRINT_RECORD = 7;

    public const int DRAFT_RECORD = 8;

    public const int MERGE_STATE_RECORD = 9;

    public const int UNADDRESSED_RECORD = 10;

    public const int PIPELINE_FINISHED_RECORD = 11;

    public const int IDLE_ADVANCE_RECORD = 12;

    public const int NEXT_PHASE_RECORD = 13;

    public const int COUNTED_RECORD = 14;

    public const int TOTAL_RECORD = 15;

    public const int IDLE_RECORD = 16;

    public const int AUTO_MERGE_RECORD = 17;

    public const int FETCHED_RECORD = 18;

    // A fake whose session and state directories are there and writable
    public static FakePullRequestRestTools Tools()
    {
        FakePullRequestRestTools tools = new();
        tools.Directories[SESSION] = true;
        tools.Directories[STATE] = true;

        return tools;
    }

    // The answers a pull request that goes on to the Work block gets: the comment reads, the required checks annotated
    // into the JSON, a fingerprint, no CI pending (the gate clear) and a merge state that does not allow settled
    public static FakePullRequestRestTools Baseline(FakePullRequestRestTools tools)
    {
        return tools
            .Answer(start: "nci /opt/tool /opt/tool github pr-review-comments", Output(status: 0, text: "[\"r\"]\n"))
            .Answer(start: "nci /opt/tool /opt/tool github pr-issue-comments", Output(status: 0, text: "[\"i\"]\n"))
            .Answer(
                start: "bcn /opt/tool /opt/tool predicate pr-annotate-required-checks",
                Output(status: 0, text: ANNOTATED + "\n")
            )
            .Answer(start: "bci /opt/tool /opt/tool fingerprint pr", Output(status: 0, text: "fp1\n"))
            .Answer(
                start: "bnn /opt/tool /opt/tool predicate pr-has-pending-ci-checks",
                Output(status: 1, text: string.Empty)
            )
            .Answer(start: "bci /opt/tool /opt/tool discovery pr-ci-gate", Output(status: 0, text: "clear\n"))
            .Answer(
                start: "dcn /opt/tool /opt/tool checks merge-state-allows-settled",
                Output(status: 1, text: string.Empty)
            );
    }

    public static ChildOutput Output(int status, string text)
    {
        return FakePullRequestRestTools.Output(status: status, text: text);
    }

    public static PullRequestRestRequest Request()
    {
        return new(
            Index: 0,
            Number: "5"u8.ToArray(),
            Repository: "acme/r1"u8.ToArray(),
            RepositoryFull: "acme/r1"u8.ToArray(),
            SessionDirectory: Encoding.UTF8.GetBytes(SESSION),
            StateDirectory: Encoding.UTF8.GetBytes(STATE),
            Command: Encoding.UTF8.GetBytes(FakePullRequestRestTools.TOOL),
            McpUrl: "https://mcp.example/mcp"u8.ToArray(),
            Login: "bot"u8.ToArray(),
            Priority: "2"u8.ToArray(),
            Attempts: "3"u8.ToArray(),
            Delay: "2"u8.ToArray(),
            SchemaVersion: "4"u8.ToArray(),
            CiTimeoutMinutes: "60"u8.ToArray(),
            UnknownMergeStateMinutes: "30"u8.ToArray(),
            MaxIdle: "3"u8.ToArray(),
            WorkItemWebhooks: Array.Empty<byte>(),
            BlockedWebhooks: Array.Empty<byte>(),
            ApprovalWebhooks: Array.Empty<byte>(),
            CharacterType: "C.UTF-8"u8.ToArray(),
            Collation: "C.UTF-8"u8.ToArray(),
            ProjectId: "PVT_1"u8.ToArray(),
            Fetched: Array.Empty<byte>(),
            CachedOptionId: Array.Empty<byte>(),
            CachedPresence: Array.Empty<byte>(),
            OptionCount: "0"u8.ToArray(),
            Options: Array.Empty<byte>(),
            AutoMergeAllowed: Array.Empty<byte>(),
            MaxTotalInvocations: "10"u8.ToArray(),
            SimplifyCap: "3"u8.ToArray(),
            ReviewCap: "15"u8.ToArray(),
            SecurityCap: "5"u8.ToArray(),
            CoverageCap: "4"u8.ToArray(),
            WorkDirectory: "/w/acme/r1/repo"u8.ToArray(),
            Path: "/bin"u8.ToArray(),
            Home: "/home/x"u8.ToArray(),
            Environment: ["LANG=C.UTF-8"u8.ToArray(), "B=2"u8.ToArray()]
        );
    }

    // The tool's 21 fields (pr-fields-for) for the pull request, with the changes given by index
    public static PullRequestOpenRead Read(params (int Index, string Value)[] changes)
    {
        string[] fields =
        [
            "OPEN",
            "false",
            "CLEAN",
            "feat/x",
            "A title",
            "abc123",
            "false",
            "[]",
            "false",
            "false",
            "false",
            "false",
            "false",
            "main",
            "false",
            "false",
            "false",
            "false",
            "true",
            string.Empty,
            "false",
        ];

        foreach ((int index, string value) in changes)
        {
            fields[index] = value;
        }

        return new(
            Number: "5"u8.ToArray(),
            Repository: "acme/r1"u8.ToArray(),
            Blocked: false,
            Json: Encoding.UTF8.GetBytes(JSON),
            Fields: [.. fields.Select(static field => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(field))]
        );
    }

    // The answer with each NUL written \0
    public static ValueTask<string> TakeAsync(FakePullRequestRestTools tools, CancellationToken cancellationToken)
    {
        return TakeAsync(tools: tools, request: Request(), read: Read(), cancellationToken: cancellationToken);
    }

    public static async ValueTask<string> TakeAsync(
        FakePullRequestRestTools tools,
        PullRequestRestRequest request,
        PullRequestOpenRead read,
        CancellationToken cancellationToken
    )
    {
        byte[] answer = await new PullRequestRest(tools).TakeAsync(
            request: request,
            read: read,
            trustedLogins: Encoding.UTF8.GetBytes(LOGINS),
            child: 1,
            cancellationToken: cancellationToken
        );

        return Escaped(answer);
    }

    // The records the run handed back, each as text
    public static IReadOnlyList<string> Records(FakePullRequestRestTools tools)
    {
        byte[] content = tools.HandedBack ?? throw new InvalidOperationException("Nothing was handed back");
        return content.Length > 0 && content[^1] == 0 ? Encoding.UTF8.GetString(content[..^1]).Split('\0') : [];
    }

    public static string Answer(string verdict)
    {
        return @"rest\0" + verdict + @"\0\09\0";
    }

    private static string Escaped(byte[] answer)
    {
        return Encoding
            .UTF8.GetString(answer)
            .Replace(oldValue: "\0", newValue: @"\0", comparisonType: StringComparison.Ordinal);
    }

    // The expected calls start calls in calls in this order, others between them
    public static void AssertOrdered(IReadOnlyList<string> calls, params string[] expected)
    {
        int at = 0;

        foreach (string call in expected)
        {
            int found = -1;

            for (int index = at; index < calls.Count && found < 0; index++)
            {
                if (calls[index].StartsWith(value: call, comparisonType: StringComparison.Ordinal))
                {
                    found = index;
                }
            }

            Assert.True(
                condition: found >= 0,
                userMessage: "Expected, in order: " + call + "\nin:\n" + string.Join('\n', calls)
            );
            at = found + 1;
        }
    }
}
