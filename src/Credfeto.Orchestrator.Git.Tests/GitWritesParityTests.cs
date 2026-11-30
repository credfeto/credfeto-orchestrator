using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

// Every fixture case, run with the real git command line on a fresh copy of the fixture's repositories: the write must
// return and leave behind what the shell function did, and, where git is the version the fixture was recorded with,
// print the same, or, for the cases marked "refuses", refuse and change nothing
public sealed class GitWritesParityTests : TestBase, IClassFixture<GitWritesParityRepositories>
{
    private const string COPY = "rm -rf \"$2\" && mkdir -p \"${2%/*}\" && cp -a \"$1\" \"$2\"";

    private readonly GitWritesParityRepositories _repositories;

    public GitWritesParityTests(GitWritesParityRepositories repositories)
    {
        this._repositories = repositories;
    }

    public static Task<TheoryData<int, string>> CasesAsync()
    {
        return GitWritesParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheWriteMatchesTheShellFunctionAsync(int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        GitWritesParityCase parity = await GitWritesParityFixture.CaseAsync(
            index: index,
            cancellationToken: cancellationToken
        );
        string directory = await this.CopyAsync(index: index, scenario: parity.Scenario);
        string repository = Path.Combine(path1: directory, path2: parity.Repository);
        Dictionary<string, string?> environment = new(this._repositories.Environment, StringComparer.Ordinal)
        {
            // git's not-a-repository message names the mount point it stopped at unless a ceiling stops it first
            ["GIT_CEILING_DIRECTORIES"] = directory,
        };
        string before = await StateAsync(
            directory: directory,
            repository: repository,
            environment: environment,
            cancellationToken: cancellationToken
        );

        if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
        {
            await Assert.ThrowsAsync<GitRefusedException>(async () =>
                await RunAsync(
                    parity: parity,
                    directory: directory,
                    environment: environment,
                    cancellationToken: cancellationToken
                )
            );
            string after = await StateAsync(
                directory: directory,
                repository: repository,
                environment: environment,
                cancellationToken: cancellationToken
            );
            Assert.Equal(expected: before, actual: after);

            return;
        }

        GitWritesParityOutcome actual = await RunAsync(
            parity: parity,
            directory: directory,
            environment: environment,
            cancellationToken: cancellationToken
        );

        if (!await SameGitAsync(cancellationToken))
        {
            // git's messages change between versions: only the status and the state are held against the fixture
            actual = actual with { Stdout = parity.Outcome.Stdout, Stderr = parity.Outcome.Stderr };
        }

        Assert.Equal(
            expected: Describe(name: name, outcome: parity.Outcome),
            actual: Describe(name: name, outcome: actual)
        );
    }

    // Runs the case's write with the real git in the copy, and returns what it printed, returned and left behind
    private static async Task<GitWritesParityOutcome> RunAsync(
        GitWritesParityCase parity,
        string directory,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken
    )
    {
        string repository = Path.Combine(path1: directory, path2: parity.Repository);
        using MemoryStream output = new();
        using MemoryStream errors = new();
        GitWrites writes = new(
            new GitProcessRunner(
                executable: "git",
                workingDirectory: directory,
                environment: environment,
                output: output,
                errors: errors
            )
        );
        // An argument may name a path in the copy (@ROOT@), as the bats harness gives it
        GitWritesParityCase rooted = parity with
        {
            Arguments = [.. parity.Arguments.Select(argument => Rooted(text: argument, directory: directory))],
        };
        int status = await WriteAsync(writes: writes, parity: rooted, repository: repository, cancellationToken);
        string state = await StateAsync(
            directory: directory,
            repository: repository,
            environment: environment,
            cancellationToken: cancellationToken
        );

        return new(
            Status: status,
            Stdout: Placeholder(text: Encoding.UTF8.GetString(output.ToArray()), directory: directory),
            Stderr: Placeholder(text: Encoding.UTF8.GetString(errors.ToArray()), directory: directory),
            State: Placeholder(text: state, directory: directory)
        );
    }

    private static string Describe(string name, GitWritesParityOutcome outcome)
    {
        return $"{name}: status {outcome.Status.ToString(CultureInfo.InvariantCulture)}, stdout [{outcome.Stdout}], "
            + $"stderr [{outcome.Stderr}], state [{outcome.State}]";
    }

    private static string Rooted(string text, string directory)
    {
        return text.Replace(
            oldValue: GitParityFixture.ROOT_PLACEHOLDER,
            newValue: directory,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static string Placeholder(string text, string directory)
    {
        return text.Replace(
            oldValue: directory,
            newValue: GitParityFixture.ROOT_PLACEHOLDER,
            comparisonType: StringComparison.Ordinal
        );
    }

    // A fresh copy of the scenario's repositories for this case alone, at <root>/case-<index>/<scenario>
    private async Task<string> CopyAsync(int index, string scenario)
    {
        string directory = Path.Combine(
            this._repositories.Root,
            "case-" + index.ToString(CultureInfo.InvariantCulture),
            scenario
        );
        BashResult copied = await BashScript.RunAsync(
            directory: this._repositories.Root,
            script: COPY,
            environment: this._repositories.Environment,
            arguments: [Path.Combine(path1: this._repositories.Root, path2: scenario), directory]
        );

        Assert.Equal(expected: 0, actual: copied.ExitCode);

        return directory;
    }

    private static async Task<string> StateAsync(
        string directory,
        string repository,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken
    )
    {
        BashResult state = await BashScript.RunAsync(
            directory: directory,
            script: await GitWritesParityFixture.StateScriptAsync(cancellationToken),
            environment: environment,
            arguments: [repository]
        );

        return state.Output;
    }

    private static async Task<bool> SameGitAsync(CancellationToken cancellationToken)
    {
        BashResult version = await BashScript.RunAsync(
            directory: Path.GetTempPath(),
            script: "git --version",
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            arguments: []
        );

        return StringComparer.Ordinal.Equals(
            x: version.Output.TrimEnd('\n'),
            y: await GitWritesParityFixture.GitVersionAsync(cancellationToken)
        );
    }

    private static async Task<int> WriteAsync(
        GitWrites writes,
        GitWritesParityCase parity,
        string repository,
        CancellationToken cancellationToken
    )
    {
        bool quiet = parity.Arguments.Contains(value: "quiet", comparer: StringComparer.Ordinal);

        return parity.Function switch
        {
            "reset_origin_remote" => await writes.ResetOriginRemoteAsync(
                repository: repository,
                url: await GitWritesParityFixture.OriginUrlAsync(cancellationToken),
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            "fetch_origin_prune" => await writes.FetchPruneAsync(
                repository: repository,
                hideErrors: quiet,
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            "checkout_branch" => await CheckoutAsync(
                writes: writes,
                parity: parity,
                repository: repository,
                force: false,
                cancellationToken: cancellationToken
            ),
            "force_checkout_branch" => await CheckoutAsync(
                writes: writes,
                parity: parity,
                repository: repository,
                force: true,
                cancellationToken: cancellationToken
            ),
            "rebase_onto_origin_main" => await writes.RebaseOntoAsync(
                repository: repository,
                upstream: "origin/main",
                abortOnFailure: parity.Arguments.Contains(value: "abort", comparer: StringComparer.Ordinal),
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            "checkout_tracking_branch" => await writes.CheckoutTrackingBranchAsync(
                repository: repository,
                branch: parity.Arguments[0],
                fallback: "main",
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            _ => await PushOrStashAsync(
                writes: writes,
                parity: parity,
                repository: repository,
                cancellationToken: cancellationToken
            ),
        };
    }

    // push_with_lease, stash_push_checkout <message> and drop_stash <ref>
    private static ValueTask<int> PushOrStashAsync(
        GitWrites writes,
        GitWritesParityCase parity,
        string repository,
        CancellationToken cancellationToken
    )
    {
        return parity.Function switch
        {
            "push_with_lease" => writes.PushWithLeaseAsync(
                repository: repository,
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            "stash_push_checkout" => writes.StashPushAsync(
                repository: repository,
                message: parity.Arguments[0],
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            "drop_stash" => writes.StashDropAsync(
                repository: repository,
                stash: parity.Arguments[0],
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            _ => CloneOrPullAsync(
                writes: writes,
                parity: parity,
                repository: repository,
                cancellationToken: cancellationToken
            ),
        };
    }

    // clone_repository <url> <dir>, pull_fast_forward <dir> and checkout_branch_in <dir> <branch> [quiet]
    private static ValueTask<int> CloneOrPullAsync(
        GitWrites writes,
        GitWritesParityCase parity,
        string repository,
        CancellationToken cancellationToken
    )
    {
        return parity.Function switch
        {
            "clone_repository" => writes.CloneAsync(
                url: parity.Arguments[0],
                directory: parity.Arguments[1],
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            "pull_fast_forward" => writes.PullFastForwardAsync(
                repository: parity.Arguments[0],
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            "checkout_branch_in" => writes.CheckoutBranchAsync(
                repository: parity.Arguments[0],
                branch: parity.Arguments[1],
                flags: new(
                    Force: false,
                    HideErrors: parity.Arguments.Skip(2).Contains(value: "quiet", comparer: StringComparer.Ordinal),
                    AbortOnFailure: false,
                    DryRun: false
                ),
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            _ => CleanOrPrecheckAsync(
                writes: writes,
                parity: parity,
                repository: repository,
                cancellationToken: cancellationToken
            ),
        };
    }

    // clean_ignored_files, checkout_detached <commit> and restore_checkout <ref>, in REPO_WORK_DIR
    private static ValueTask<int> CleanOrPrecheckAsync(
        GitWrites writes,
        GitWritesParityCase parity,
        string repository,
        CancellationToken cancellationToken
    )
    {
        return parity.Function switch
        {
            "clean_ignored_files" => writes.CleanIgnoredAsync(
                repository: repository,
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            "checkout_detached" => writes.CheckoutDetachedAsync(
                repository: repository,
                commit: parity.Arguments[0],
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            "restore_checkout" => writes.RestoreCheckoutAsync(
                repository: repository,
                reference: parity.Arguments[0],
                dryRun: null,
                cancellationToken: cancellationToken
            ),
            _ => throw new InvalidOperationException("No write for " + parity.Function),
        };
    }

    // checkout_branch <branch> [quiet] and force_checkout_branch <branch> [quiet]
    private static ValueTask<int> CheckoutAsync(
        GitWrites writes,
        GitWritesParityCase parity,
        string repository,
        bool force,
        CancellationToken cancellationToken
    )
    {
        return writes.CheckoutBranchAsync(
            repository: repository,
            branch: parity.Arguments[0],
            flags: new(
                Force: force,
                HideErrors: parity.Arguments.Skip(1).Contains(value: "quiet", comparer: StringComparer.Ordinal),
                AbortOnFailure: false,
                DryRun: false
            ),
            dryRun: null,
            cancellationToken: cancellationToken
        );
    }
}
