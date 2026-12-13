using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// Every fixture case, written through the state command line over the same files: the write must print, return and
// leave behind what the shell function did, or, for the cases marked "refuses", refuse (or fail) and leave every file
// as it was; a write with no bash since slice 86 must exit with the case's tool_status, and refuse (exit 3) exactly
// the cases marked "refuses"
[SupportedOSPlatform("linux")]
[Collection(UmaskSerial.Name)]
public sealed class StateWritesParityTests : TestBase
{
    private const string PR = "PullRequest";
    private const string ISSUE = "Issue";

    // The umask test/oneshot-state-writes-parity.bats builds the files under
    private const int BUILD_UMASK = 0x12;

    // The writes that always ask the tool since slice 86 (the record writes since slice 87, the per-item directories
    // since slice 88), with no bash: the tool runs the steps bash ran, and exits with the case's tool_status (3, with
    // every file as it was, for a case it refuses)
    private static readonly HashSet<string> StepWrites = new(
        [
            "save_infra_failure_count",
            "save_pr_invocation_counts",
            "save_issue_invocation_counts",
            "save_env_unblock_attempts",
            "save_rate_limit",
            "clear_owner_rate_limit",
            "mark_capped_block_for_forgiveness",
            "mark_env_unblock_cap_notified",
            "mark_issue_plan_block",
            "mark_issue_blocked_replan",
            "mark_background_stall",
            "clear_infra_failure_count",
            "clear_preflight_failure",
            "clear_runaway_blocked_marker",
            "reset_env_unblock_attempts",
            "clear_issue_plan_block_marker",
            "clear_issue_blocked_replan_marker",
            "clear_background_stall_marker",
            "clear_last_diagnostic",
            "clear_blocked_marker",
            "rearm_closed_issue_markers",
            "save_daily_digest_marker",
            "prune_session_denials_files",
            "save_precheck_result",
            "save_last_diagnostic",
            "record_pull_duration",
            "record_preflight_failure",
            "append_session_denials_line",
            "ensure_item_state_dir",
            "link_pivot_pr_item_dir",
            "link_pivot_pr_transcripts",
            "link_pivot_pr_codegraph_index",
        ],
        StringComparer.Ordinal
    );

    // The locale a case without one of its own runs the tool under (bash recorded it in C.UTF-8 and en_GB.UTF-8)
    private const string DEFAULT_LOCALE = "C.UTF-8";

    public static Task<TheoryData<string, int, string>> CasesAsync()
    {
        return StateWritesParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheWriteMatchesTheShellFunctionAsync(string fixture, int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        StateWritesParityCase parity = await StateWritesParityFixture.CaseAsync(
            fixture: fixture,
            index: index,
            cancellationToken: cancellationToken
        );
        int umask = NativeMethods.SetUmask(BUILD_UMASK);
        DirectoryInfo root = Directory.CreateTempSubdirectory("state-writes-parity-");

        try
        {
            string state = root.FullName + "/state";
            await StateWritesTree.CreateAsync(state: state, parity: parity, cancellationToken: cancellationToken);
            IReadOnlyList<string> before = await StateWritesTree.ListAsync(
                state: state,
                cancellationToken: cancellationToken
            );

            (int status, string printed, string error) = await RunAsync(
                state: state,
                parity: parity,
                cancellationToken: cancellationToken
            );

            if (StepWrites.Contains(parity.Function))
            {
                await CheckStepsAsync(
                    state: state,
                    parity: parity,
                    before: before,
                    run: (status, printed, error),
                    cancellationToken: cancellationToken
                );

                return;
            }

            await CheckShellAsync(
                name: name,
                state: state,
                parity: parity,
                before: before,
                run: (status, printed, error),
                cancellationToken: cancellationToken
            );
        }
        finally
        {
            NativeMethods.SetUmask(umask);
            StateWritesTree.Remove(root);
        }
    }

    // A write that still has its bash: the tool must print, return and leave what bash did, or, for a case marked
    // "refuses", refuse (or fail) and leave every file as it was
    private static async Task CheckShellAsync(
        string name,
        string state,
        StateWritesParityCase parity,
        IReadOnlyList<string> before,
        (int Status, string Printed, string Error) run,
        CancellationToken cancellationToken
    )
    {
        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
        {
            // A refused write prints nothing: bash then prints what the function prints
            Assert.Equal(expected: $"{name}: printed ", actual: $"{name}: printed {run.Printed}");
            Assert.Contains(expected: run.Status, collection: [StateCommandRunner.Refused, StateCommandRunner.Failed]);
            Assert.Equal(
                expected: before,
                actual: await StateWritesTree.ListAsync(state: state, cancellationToken: cancellationToken)
            );

            return;
        }

        Assert.Equal(expected: $"{name}: printed {parity.Stdout}", actual: $"{name}: printed {run.Printed}");
        Assert.Equal(
            expected: $"{name}: status {StateWritesParityFixture.Invariant(parity.Status)}",
            actual: $"{name}: status {StateWritesParityFixture.Invariant(run.Status)}"
        );
        Assert.Equal(
            expected: parity.Left,
            actual: await StateWritesTree.ListAsync(state: state, cancellationToken: cancellationToken)
        );
        Assert.Equal(expected: string.Empty, actual: run.Error);
    }

    // A write with no bash since slice 86: the tool prints what the function printed (record_preflight_failure alone
    // prints anything) or, for link-pivot-dir, the case's tool_stdout, exits with the case's tool_status, writes one
    // warning line for each step that failed, and leaves exactly what bash left (every file as it was, and nothing
    // printed, when it refuses)
    private static async Task CheckStepsAsync(
        string state,
        StateWritesParityCase parity,
        IReadOnlyList<string> before,
        (int Status, string Printed, string Error) run,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string> left = await StateWritesTree.ListAsync(
            state: state,
            cancellationToken: cancellationToken
        );
        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
        {
            Assert.Equal(expected: string.Empty, actual: run.Printed);
            Assert.Equal(expected: StateCommandRunner.Refused, actual: run.Status);
            Assert.Equal(expected: before, actual: left);

            return;
        }

        Assert.Equal(expected: parity.ToolStatus ?? StateQueries.Answered, actual: run.Status);
        Assert.Equal(expected: parity.Left, actual: left);
        Assert.Equal(expected: Printed(parity: parity, status: run.Status), actual: run.Printed);

        if (run.Status == StateQueries.Answered && !Warns(parity.Function))
        {
            Assert.Equal(expected: string.Empty, actual: run.Error);
        }
        else
        {
            Assert.All(collection: run.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries), action: line =>
                Assert.StartsWith(
                    expectedStartString: "credfeto-orchestrator: state: ",
                    actualString: line,
                    comparisonType: StringComparison.Ordinal
                )
            );
        }
    }

    // What the tool prints, as printf %b text: link-pivot-dir's words (tool_stdout), else what the function printed
    // when the write worked
    private static string Printed(StateWritesParityCase parity, int status)
    {
        if (parity.ToolStdout is not null)
        {
            return PrintfEscapes.Encode(PrintfEscapes.Decode(parity.ToolStdout));
        }

        return status == StateQueries.Answered ? parity.Stdout : string.Empty;
    }

    // record_pull_duration passes on what its grep says on stderr (a history it cannot read, or binary), even when
    // the write works
    private static bool Warns(string function)
    {
        return StringComparer.Ordinal.Equals(x: function, y: "record_pull_duration");
    }

    // The write under the case's umask, as the tool inherits bash's
    private static async Task<(int Status, string Printed, string Error)> RunAsync(
        string state,
        StateWritesParityCase parity,
        CancellationToken cancellationToken
    )
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();
        byte[] input = StringComparer.Ordinal.Equals(x: parity.Function, y: "save_last_diagnostic")
            ? [.. PrintfEscapes.Decode(parity.Arguments[2]), (byte)'\n']
            : [];
        StateCommandRunner runner = new(
            queries: new StateQueries(TimeProvider.System),
            input: () => new MemoryStream(input),
            environment: name => Variable(parity: parity, name: name)
        );

        string directory = Environment.CurrentDirectory;
        NativeMethods.SetUmask(parity.Umask);

        try
        {
            if (parity.Cwd is not null)
            {
                // A relative argument names a path from the directory the function ran in
                Environment.CurrentDirectory = state + "/" + StateWritesTree.Decoded(parity.Cwd);
            }

            int status = StateQueries.Answered;

            // A function that removes two files runs one command for each, as lib/state does
            foreach (IReadOnlyList<string> command in Commands(state: state, parity: parity))
            {
                int ran = await runner.RunAsync(
                    args: command,
                    output: output,
                    error: error,
                    cancellationToken: cancellationToken
                );
                status = Combined(function: parity.Function, status: status, ran: ran);
            }

            return (status, PrintfEscapes.Encode(output.ToArray()), error.ToString());
        }
        finally
        {
            Environment.CurrentDirectory = directory;
            NativeMethods.SetUmask(BUILD_UMASK);
        }
    }

    // The highest exit for a step write, as lib/state goes on to its next command whatever the first gave; the first
    // that is not an answer for any other
    private static int Combined(string function, int status, int ran)
    {
        if (StepWrites.Contains(function))
        {
            return Math.Max(val1: status, val2: ran);
        }

        return status == StateQueries.Answered ? ran : status;
    }

    // A case's TZ global is exported to bash and the tool, and its locale (C.UTF-8 unless it has one) as LC_ALL, with
    // LC_CTYPE, LC_COLLATE and LANG unset; any other variable is the test's own
    private static string? Variable(StateWritesParityCase parity, string name)
    {
        if (parity.Globals.TryGetValue(key: name, value: out string? value))
        {
            return value;
        }

        return name switch
        {
            "LC_ALL" => parity.Locale ?? DEFAULT_LOCALE,
            "LC_CTYPE" or "LC_COLLATE" or "LANG" => null,
            _ => Environment.GetEnvironmentVariable(name),
        };
    }

    // The commands the lib/state function runs the tool with
    private static IReadOnlyList<IReadOnlyList<string>> Commands(string state, StateWritesParityCase parity)
    {
        // A step write whose function took no step the tool takes (a capped-block mark for an item under its caps)
        // does not ask the tool
        if (StepWrites.Contains(parity.Function) && parity.ToolStatus is null)
        {
            return [];
        }

        return StateEditsArguments.Commands(state: state, parity: parity)
            ?? StateDirectoriesArguments.Commands(state: state, parity: parity)
            ?? [Arguments(state: state, parity: parity)];
    }

    // What _state_tool_wrote passes for each lib/state function of the second slice
    private static IReadOnlyList<string> Arguments(string state, StateWritesParityCase parity)
    {
        string session = state + "/owner/repo";
        IReadOnlyList<string> args = [.. parity.Arguments.Select(StateWritesTree.Decoded)];

        return parity.Function switch
        {
            "save_infra_failure_count" =>
            [
                .. Item(query: "save-infra-failures", session: session, type: args[0], id: args[1]),
                "--count",
                args[2],
            ],
            "save_pr_invocation_counts" => Invocations(session: session, type: PR, args: args),
            "save_issue_invocation_counts" => Invocations(session: session, type: ISSUE, args: args),
            "save_env_unblock_attempts" =>
            [
                "state",
                "save-env-unblock-attempts",
                "--session-dir",
                session,
                "--id",
                args[0],
                "--total",
                args[1],
            ],
            "save_rate_limit" =>
            [
                "state",
                "save-rate-limit",
                "--state-dir",
                state,
                "--owner",
                parity.Globals.GetValueOrDefault(key: "OWNER", defaultValue: "owner"),
                "--reset",
                args[0],
            ],
            "save_precheck_result" =>
            [
                "state",
                "save-precheck-result",
                "--session-dir",
                session,
                "--key",
                args[0],
                "--sha",
                args[1],
                "--status",
                args[2],
            ],
            _ => Item(query: "save-last-diagnostic", session: session, type: args[0], id: args[1]),
        };
    }

    private static IReadOnlyList<string> Invocations(string session, string type, IReadOnlyList<string> args)
    {
        return
        [
            .. Item(query: "save-invocations", session: session, type: type, id: args[0]),
            "--total",
            args[1],
            "--idle",
            args[2],
        ];
    }

    private static IReadOnlyList<string> Item(string query, string session, string type, string id)
    {
        return ["state", query, "--session-dir", session, "--type", type, "--id", id];
    }
}
