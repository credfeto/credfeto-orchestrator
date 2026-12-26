using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// Every fixture case, asked through the state command line over the same state files: the query must print, return
// and leave behind what the shell function did, or refuse the cases marked "refuses". The reads whose bash fallback
// is gone (StateParityFixture.AlwaysAnsweredFunctions) must answer every case whatever it is marked, the counter and
// rate-limit reads and the digest's first due day in the case's locale (--ctype and --collate) and the digest in its
// TZ, apart from an argument that is not UTF-8, which .NET's argv cannot hold.
[SupportedOSPlatform("linux")]
public sealed class StateParityTests : TestBase
{
    private const string OWNER = "owner";
    private const string PR = "PullRequest";
    private const string ISSUE = "Issue";

    // PULL_DURATION_MIN_SAMPLES's lib/globals default, for a case that does not set it
    private const string DEFAULT_MIN_SAMPLES = "5";

    // SESSION_DENIALS_RETENTION_DAYS's lib/globals value, for a case that does not set it
    private const string DEFAULT_RETENTION_DAYS = "30";

    private const string SUMMARY_FUNCTION = "summarise_session_denials_day";

    // The only stderr a query may write: the warning for a NUL byte bash's command substitution drops, as bash warns
    // (grep's "binary file matches" and read's silent drop give none)
    private const string NUL_WARNING = "credfeto-orchestrator: state: warning: ignored a NUL byte in ";
    private const string JQ_ERROR = "credfeto-orchestrator: state: jq: error: ";

    public static Task<TheoryData<string, int, string, string>> CasesAsync()
    {
        return StateParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheQueryMatchesTheShellFunctionAsync(string fixture, int index, string name, string locale)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        StateParityCase parity = await StateParityFixture.CaseAsync(
            resource: fixture,
            index: index,
            cancellationToken: cancellationToken
        );
        DirectoryInfo root = Directory.CreateTempSubdirectory("state-parity-");

        try
        {
            string state = root.FullName + "/state";
            Directory.CreateDirectory(state + "/" + OWNER + "/repo");
            await CreateFilesAsync(state: state, parity: parity, cancellationToken: cancellationToken);

            await using StringWriter error = new(CultureInfo.InvariantCulture);
            await using MemoryStream output = new();
            int status = await Runner(parity)
                .RunAsync(
                    args: Arguments(state: state, parity: parity, locale: locale),
                    output: output,
                    error: error,
                    cancellationToken: cancellationToken
                );

            if (ExpectsRefusal(parity))
            {
                Assert.Equal(expected: $"{name}: {StateCommandRunner.Refused}", actual: $"{name}: {status}");

                return;
            }

            if (status == StateQueries.Stale)
            {
                // is_owner_rate_limited removes the stale file and returns 1
                File.Delete(StatePaths.RateLimit(stateDirectory: state, owner: OWNER));
                status = StateQueries.NotFound;
            }

            Assert.Equal(
                expected: Describe(name: name, status: Status(parity), stdout: PrintfEscapes.Decode(parity.Stdout)),
                actual: Describe(name: name, status: status, stdout: output.ToArray())
            );
            Assert.Equal(expected: parity.Remaining, actual: Remaining(state));
            AssertOnlyNulWarnings(name: name, parity: parity, error: error.ToString());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // The tool with the case's TZ and TZDIR (unset when the case has none) as its environment
    private static StateCommandRunner Runner(StateParityCase parity)
    {
        return new(
            queries: new StateQueries(TimeProvider.System),
            input: () => Stream.Null,
            environment: name => parity.Globals.TryGetValue(key: name, value: out string? value) ? value : null
        );
    }

    private static bool ExpectsRefusal(StateParityCase parity)
    {
        if (
            !StateParityFixture.AlwaysAnsweredFunctions.Contains(
                value: parity.Function,
                comparer: StringComparer.Ordinal
            )
        )
        {
            return StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses");
        }

        // The one refusal left: .NET hands Main an argument that is not UTF-8 with U+FFFD in place of the bad bytes,
        // which session-outcome still answers (no such byte counts in its answer)
        return !StringComparer.Ordinal.Equals(x: parity.Function, y: "session_outcome")
            && parity.Arguments.Any(argument => Decoded(argument).Contains('\uFFFD', StringComparison.Ordinal));
    }

    // Nothing on stderr, or one NUL warning when a file the case starts with holds a NUL byte, or jq's error for a
    // session-denials file jq could not open or read
    private static void AssertOnlyNulWarnings(string name, StateParityCase parity, string error)
    {
        bool holdsNul = parity.Files.Any(file =>
            file.Link is null && PrintfEscapes.Decode(file.Content).Contains((byte)0)
        );
        string[] lines = error.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        bool onlyWarning =
            holdsNul
            && lines.Length == 1
            && lines[0].StartsWith(value: NUL_WARNING, comparisonType: StringComparison.Ordinal);

        bool onlyJqError =
            Status(parity) != 0
            && StringComparer.Ordinal.Equals(x: parity.Function, y: SUMMARY_FUNCTION)
            && lines.Length == 1
            && lines[0].StartsWith(value: JQ_ERROR, comparisonType: StringComparison.Ordinal);

        Assert.True(
            condition: lines.Length == 0 || onlyWarning || onlyJqError,
            userMessage: $"{name}: unexpected stderr {error}"
        );
    }

    // The status the tool gives: summarise_session_denials_day returns jq's 2 for a file it cannot open, where the
    // tool answers 1
    private static int Status(StateParityCase parity)
    {
        return parity.Status != 0 && StringComparer.Ordinal.Equals(x: parity.Function, y: SUMMARY_FUNCTION)
            ? StateQueries.NotFound
            : parity.Status;
    }

    private static string Describe(string name, int status, ReadOnlySpan<byte> stdout)
    {
        return $"{name}: status {status.ToString(CultureInfo.InvariantCulture)}, printed {Convert.ToHexString(stdout)}";
    }

    private static string Decoded(string text)
    {
        // An argument or name that is not UTF-8 reaches .NET with the bad bytes replaced, as on the command line
        return Encoding.UTF8.GetString(PrintfEscapes.Decode(text));
    }

    // The state files, built as the shell parity tests (deleted) built them
    private static async Task CreateFilesAsync(
        string state,
        StateParityCase parity,
        CancellationToken cancellationToken
    )
    {
        foreach (StateParityFile file in parity.Files)
        {
            string path = state + "/" + Decoded(file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? state);

            if (file.Directory)
            {
                Directory.CreateDirectory(path);
            }
            else if (file.Link is not null)
            {
                File.CreateSymbolicLink(path: path, pathToTarget: Decoded(file.Link));
            }
            else if (file.Fifo)
            {
                NativeMethods.Fifo(path);
            }
            else
            {
                await File.WriteAllBytesAsync(
                    path: path,
                    bytes: PrintfEscapes.Decode(file.Content),
                    cancellationToken: cancellationToken
                );
            }
        }

        foreach (StateParityFile file in parity.Files.Where(file => file.Mode is not null))
        {
            File.SetUnixFileMode(
                path: state + "/" + Decoded(file.Path),
                mode: (UnixFileMode)Convert.ToInt32(value: file.Mode, fromBase: 8)
            );
        }
    }

    // What _state_tool_read passes for each lib/state function
    private static IReadOnlyList<string> Arguments(string state, StateParityCase parity, string locale)
    {
        IReadOnlyList<string> query = QueryArguments(state: state, parity: parity);

        // As lib/state passes ${LC_ALL:-...}: the case's locale for both categories
        return StateParityFixture.LocaleFunctions.Contains(value: parity.Function, comparer: StringComparer.Ordinal)
            ? [.. query, "--ctype", locale, "--collate", locale]
            : query;
    }

    private static IReadOnlyList<string> QueryArguments(string state, StateParityCase parity)
    {
        string session = state + "/" + OWNER + "/repo";
        IReadOnlyList<string> args = [.. parity.Arguments.Select(Decoded)];

        return parity.Function switch
        {
            "load_infra_failure_count" => Item(query: "infra-failures", session: session, type: args[0], id: args[1]),
            "load_env_unblock_attempts" => ["state", "env-unblock-attempts", "--session-dir", session, "--id", args[0]],
            "load_pr_invocation_counts" => Item(query: "invocations", session: session, type: PR, id: args[0]),
            "load_issue_invocation_counts" => Item(query: "invocations", session: session, type: ISSUE, id: args[0]),
            "issue_plan_block_marked" => Marker(session: session, type: ISSUE, id: args[0], kind: "plan-block"),
            "issue_blocked_replan_marked" => Marker(session: session, type: ISSUE, id: args[0], kind: "blocked-replan"),
            "background_stall_marked" => Marker(session: session, type: args[0], id: args[1], kind: "background-stall"),
            "runaway_blocked_marked" => Marker(session: session, type: args[0], id: args[1], kind: "runaway-blocked"),
            "load_last_diagnostic" => Item(query: "last-diagnostic", session: session, type: args[0], id: args[1]),
            "runaway_backstop" => Backstop(session: session, args: args),
            "session_outcome" => Outcome(args),
            "load_precheck_result" =>
            [
                "state",
                "precheck-result",
                "--session-dir",
                session,
                "--key",
                args[0],
                "--sha",
                args[1],
            ],
            "pull_duration_baseline" =>
            [
                "state",
                "pull-duration-baseline",
                "--state-dir",
                state,
                "--owner",
                OWNER,
                "--min-samples",
                parity.Globals.GetValueOrDefault(key: "PULL_DURATION_MIN_SAMPLES", defaultValue: DEFAULT_MIN_SAMPLES),
            ],
            "is_owner_rate_limited" => ["state", "rate-limit", "--state-dir", state, "--owner", OWNER],
            StateParityFixture.DigestFunction =>
            [
                "state",
                "digest-due",
                "--state-dir",
                state,
                "--owner",
                args[0],
                "--today",
                args[1],
                "--retention-days",
                parity.Globals.GetValueOrDefault(
                    key: "SESSION_DENIALS_RETENTION_DAYS",
                    defaultValue: DEFAULT_RETENTION_DAYS
                ),
            ],
            _ => ["state", "session-denials-summary", "--file", state + "/" + args[0]],
        };
    }

    private static IReadOnlyList<string> Item(string query, string session, string type, string id)
    {
        return ["state", query, "--session-dir", session, "--type", type, "--id", id];
    }

    // state runaway-backstop for runaway_backstop's type, id, total and max
    private static IReadOnlyList<string> Backstop(string session, IReadOnlyList<string> args)
    {
        return
        [
            .. Item(query: "runaway-backstop", session: session, type: args[0], id: args[1]),
            "--total",
            args[2],
            "--max",
            args[3],
        ];
    }

    // state session-outcome for record_session_outcome's quit flag, denial count and no-progress flag
    private static IReadOnlyList<string> Outcome(IReadOnlyList<string> args)
    {
        return ["state", "session-outcome", "--quit", args[0], "--denials", args[1], "--no-progress", args[2]];
    }

    private static IReadOnlyList<string> Marker(string session, string type, string id, string kind)
    {
        return [.. Item(query: "marker", session: session, type: type, id: id), "--kind", kind];
    }

    // Every path under the state directory, links not followed, as find . | LC_ALL=C sort lists them, each as printf
    // %b text
    private static IReadOnlyList<string> Remaining(string state)
    {
        List<string> paths = [];
        AddEntries(directory: new(state), relative: ".", paths: paths);

        return [.. paths.Select(Encoding.UTF8.GetBytes).Order(ByteOrder.Instance).Select(PrintfEscapes.Encode)];
    }

    private static void AddEntries(DirectoryInfo directory, string relative, List<string> paths)
    {
        foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
        {
            string path = relative + "/" + entry.Name;
            paths.Add(path);

            if (entry is DirectoryInfo subdirectory && entry.LinkTarget is null)
            {
                AddEntries(directory: subdirectory, relative: path, paths: paths);
            }
        }
    }
}
