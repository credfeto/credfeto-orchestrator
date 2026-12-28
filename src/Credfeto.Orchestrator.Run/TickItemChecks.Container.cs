using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// run_precommit_precheck (lib/podman) with ensure_agent_container_ready and the pre-check's part of
// prepare_claude_container_args (slice 128 of 128 of #252): the agent image run with ORCHESTRATOR_PRECHECK=1 and
// CLAUDECODE=1, so its entrypoint runs pre-commit-check instead of claude, with nothing only an agent session uses (no
// token secrets, no GPG signing, no persistent Claude state), through the tool's podman run-container under its own
// limit. A failed run's container is removed if it is still there. Status: timeout (124, or 137 once timeout had to
// kill it), error (no start marker in the log), pass (0) or fail
public sealed partial class TickItemChecks
{
    private const string PRECHECK_NOTE = "Pre-commit pre-check (#1785): no agent session runs in this container.";

    private const int TIMED_OUT = 124;

    private const int KILLED = 137;

    private const int NOT_RUN = 125;

    // The status of a die in bash's pre-check subshell
    private const int DIED = 1;

    private async ValueTask RunPrecheckAsync(TickPrecheckRun run, string log, CancellationToken cancellationToken)
    {
        if (!this._tools.WriteText(path: log, content: string.Empty))
        {
            run.Fail("the log file could not be created");

            return;
        }

        string container = "orchestrator-" + run.Repository.Owner;
        await this.EnsureContainerReadyAsync(run: run, container: container, cancellationToken: cancellationToken);
        await this.ResolveMemoryAsync(cancellationToken);

        TickPrecheckFiles files = this.MakeFiles();

        try
        {
            List<string> arguments = await this.RunArgumentsAsync(
                run: run,
                container: container,
                files: files,
                cancellationToken
            );
            int exit = await this.ValidatedRunAsync(
                arguments: arguments,
                container: container,
                log: log,
                cancellationToken: cancellationToken
            );

            if (exit != 0)
            {
                await this.RemoveFailedContainerAsync(
                    container: container,
                    exit: exit,
                    cancellationToken: cancellationToken
                );
            }

            this.Judge(run: run, exit: exit, log: log);
        }
        finally
        {
            _ = this._tools.Delete(files.ClaudeMd);
            _ = this._tools.DeleteTree(files.Scratch);
        }
    }

    // validate_bind_mounts, then the run: a mount that fails the check is the die of bash's pre-check subshell, which
    // ended only the check (status 1, nothing run), so the check is judged as a run that never started
    private async ValueTask<int> ValidatedRunAsync(
        List<string> arguments,
        string container,
        string log,
        CancellationToken cancellationToken
    )
    {
        string? problem = BindMounts.Problem(
            arguments: arguments,
            isSocket: this._tools.IsSocket,
            exists: this._tools.Exists
        );

        if (problem is not null)
        {
            await this._tools.DieTextAsync(message: problem, cancellationToken: cancellationToken);

            return DIED;
        }

        await this._tools.InfoAsync(
            message: "Running pre-commit-check in container "
                + container
                + " (limit "
                + this._settings.PrecheckTimeoutMinutes
                + " minutes)...",
            cancellationToken: cancellationToken
        );

        return await this.RunContainerAsync(arguments: arguments, log: log, cancellationToken: cancellationToken);
    }

    // timeout (124, or 137 once timeout killed it), error without the start marker, pass (0) or fail
    private void Judge(TickPrecheckRun run, int exit, string log)
    {
        string text = this._tools.ReadText(log) ?? string.Empty;

        if (exit is TIMED_OUT or KILLED)
        {
            run.Status = TIMEOUT;
        }
        else if (!text.Contains(value: this._settings.PrecheckStartMarker, comparisonType: StringComparison.Ordinal))
        {
            run.Fail("pre-commit-check did not start in the agent image (exit " + TickDiscord.Number(exit) + ")");
        }
        else
        {
            run.Status = exit == 0 ? PASS : FAIL;
        }
    }

    // ensure_agent_container_ready: a leftover container that is not running is removed; one that is, or one whose
    // state cannot be read, ends the tick after the claude-error notice; then the image is pulled once a run
    private async ValueTask EnsureContainerReadyAsync(
        TickPrecheckRun run,
        string container,
        CancellationToken cancellationToken
    )
    {
        TickToolOutput exists = await this.PodmanAsync(["container-exists", "--name", container], cancellationToken);

        if (exists.Status is not (0 or 1))
        {
            await this.DieWithErrorAsync(
                run: run,
                message: "Could not tell whether container " + container + " already exists - not launching",
                cancellationToken
            );
        }

        if (exists.Status == 0)
        {
            await this.RemoveLeftoverAsync(run: run, container: container, cancellationToken: cancellationToken);
        }

        await this.PullImageOnceAsync(
            repository: run.Repository,
            itemType: run.ItemType,
            itemId: run.ItemId,
            cancellationToken
        );
    }

    // A leftover container is removed only when it is known not to be running
    private async ValueTask RemoveLeftoverAsync(
        TickPrecheckRun run,
        string container,
        CancellationToken cancellationToken
    )
    {
        TickToolOutput running = await this.PodmanAsync(["container-running", "--name", container], cancellationToken);

        if (running.Status == 0)
        {
            await this.DieWithErrorAsync(
                run: run,
                message: "Container "
                    + container
                    + " already exists and is running - remove it manually before running",
                cancellationToken
            );
        }

        if (running.Status != 1)
        {
            await this.DieWithErrorAsync(
                run: run,
                message: "Container "
                    + container
                    + " already exists and whether it is running could not be read - not removing it",
                cancellationToken
            );
        }

        await this._tools.WarnAsync(
            message: "Removing leftover (non-running) container " + container + " from a previous run",
            cancellationToken
        );
        TickToolOutput removed = await this._tools.ToolAsync(
            call: new(["podman", "remove-container", "--name", container]),
            cancellationToken
        );

        if (removed.Status != 0)
        {
            await this.DieWithErrorAsync(
                run: run,
                message: "Failed to remove leftover container " + container,
                cancellationToken
            );
        }
    }

    private async ValueTask DieWithErrorAsync(TickPrecheckRun run, string message, CancellationToken cancellationToken)
    {
        await this.DeathNoticeAsync(
            repository: run.Repository,
            item: (run.ItemType, run.ItemId),
            kind: "claude-error",
            text: message,
            cancellationToken: cancellationToken
        );

        throw new TickDiedException(message);
    }

    // The arguments podman run takes before the image, as prepare_claude_container_args builds them for the pre-check
    private async ValueTask<List<string>> RunArgumentsAsync(
        TickPrecheckRun run,
        string container,
        TickPrecheckFiles files,
        CancellationToken cancellationToken
    )
    {
        TickSettings s = this._settings;
        TickRepository repository = run.Repository;
        List<string> arguments = this.BaseArguments(repository: repository, container: container, files: files);

        if (this._run.PodmanCgroupParent.Length > 0)
        {
            arguments.AddRange(["--cgroup-parent", this._run.PodmanCgroupParent]);
        }

        await this.AddSshAgentAsync(arguments: arguments, cancellationToken: cancellationToken);
        arguments.AddRange(await this.SecretMasksAsync(repository: repository, cancellationToken: cancellationToken));
        arguments.AddRange(["--volume", files.ClaudeMd + ":/home/developer/.claude/CLAUDE.md:ro"]);
        AddEnvironment(arguments: arguments, name: "GIT_USER_NAME", value: s.GitUserName);
        AddEnvironment(arguments: arguments, name: "GIT_USER_EMAIL", value: s.GitUserEmail);
        string url = Discord.ItemUrl.Build(
            itemType: run.ItemType,
            itemId: run.ItemId,
            repo: string.Empty,
            defaultRepo: repository.RepoFull
        );
        arguments.AddRange(["--env", "WORK_ITEM_URL=" + url]);
        AddEnvironment(arguments: arguments, name: "GH_HOST", value: NormalizeHost(s.GhHost));
        arguments.AddRange([
            "--env",
            "CLAUDE_CODE_AUTO_COMPACT_WINDOW=" + s.ClaudeCodeAutoCompactWindow,
            "--env",
            "CODEGRAPH_INIT_TIMEOUT_SECS=" + s.CodegraphInitTimeoutSecs,
            "--env",
            "ORCHESTRATOR_PRECHECK=1",
            "--env",
            "CLAUDECODE=1",
        ]);

        return arguments;
    }

    // The run options, the memory limit and the three mounts every agent container has
    private List<string> BaseArguments(TickRepository repository, string container, TickPrecheckFiles files)
    {
        TickSettings s = this._settings;
        string memory = this._run.AgentContainerMemory;

        return
        [
            "run",
            "--name",
            container,
            "--rm",
            "--interactive",
            "--userns=keep-id:uid=1000,gid=1000",
            "--user",
            "0:0",
            "--cpus=4",
            "--memory=" + memory,
            "--memory-swap=" + memory,
            "--pids-limit=4096",
            "--init",
            "--volume",
            repository.RepoWorkDir + ":" + s.ContainerRepoPath + ":rw",
            "--volume",
            repository.RulesDir + ":" + s.ContainerRulesPath + ":ro",
            "--volume",
            files.Scratch + ":" + s.ContainerScratchPath + ":rw",
            "--replace",
        ];
    }

    // The run's ssh-agent socket mounted when there is one
    private async ValueTask AddSshAgentAsync(List<string> arguments, CancellationToken cancellationToken)
    {
        string socket = this._tools.Variable("SSH_AUTH_SOCK") ?? string.Empty;

        if (socket.Length > 0 && this._tools.IsSocket(socket))
        {
            arguments.AddRange([
                "--volume",
                socket + ":/tmp/ssh-agent.sock:ro",
                "--env",
                "SSH_AUTH_SOCK=/tmp/ssh-agent.sock",
            ]);

            return;
        }

        await this._tools.WarnAsync(
            message: "SSH_AUTH_SOCK is not set or socket is absent - SSH git operations will not be available in the"
                + " agent container",
            cancellationToken: cancellationToken
        );
    }

    // _podman_tool_ran: the podman arguments, the image and its --version go to the tool on stdin, NUL-ended; the
    // status file says the container started ("started") and then timeout's status. No answer is 125, a run that never
    // started
    private async ValueTask<int> RunContainerAsync(
        List<string> arguments,
        string log,
        CancellationToken cancellationToken
    )
    {
        string statusFile = log + ".run-status";
        _ = this._tools.Delete(statusFile);
        List<string> words = [.. arguments, this._settings.OrchestratorImage, "--version"];
        byte[] input = Encoding.UTF8.GetBytes(string.Concat(words.Select(static word => word + "\0")));
        int status = await this._tools.ToolToFileAsync(
            arguments:
            [
                "podman",
                "run-container",
                "--timeout",
                this._settings.PrecheckTimeoutSecs,
                "--kill-after",
                this._settings.AgentContainerKillAfter,
                "--logged-arguments",
                TickDiscord.Number(arguments.Count + 1),
                "--status-file",
                statusFile,
            ],
            input: input,
            outputPath: log,
            cancellationToken: cancellationToken
        );
        string[] lines = (this._tools.ReadText(statusFile) ?? string.Empty).Split('\n');
        _ = this._tools.Delete(statusFile);

        if (!StringComparer.Ordinal.Equals(x: lines[0], y: "started"))
        {
            await this._tools.WarnAsync(
                message: "podman run-container failed (exit " + TickDiscord.Number(status) + "); the run not done",
                cancellationToken: cancellationToken
            );

            return NOT_RUN;
        }

        if (lines.Length > 1 && TickNumbers.Count(lines[1]) is { } ran)
        {
            return (int)ran;
        }

        await this._tools.WarnAsync(
            message: "podman run-container stopped while the container ran (exit "
                + TickDiscord.Number(status)
                + "); not running it again",
            cancellationToken: cancellationToken
        );

        return status;
    }

    // A failed run's container removed when it is still there, so the agent launch after it never meets it
    private async ValueTask RemoveFailedContainerAsync(string container, int exit, CancellationToken cancellationToken)
    {
        TickToolOutput present = await this.PodmanAsync(["has-container", "--name", container], cancellationToken);
        string code = TickDiscord.Number(exit);

        if (present.Status == 0)
        {
            TickToolOutput removed = await this._tools.ToolAsync(
                call: new(["podman", "remove-container", "--name", container, "--hide-output"]),
                cancellationToken: cancellationToken
            );

            if (removed.Status != 0)
            {
                await this._tools.WarnAsync(
                    message: "Failed to remove the pre-check container "
                        + container
                        + " (pre-check exit "
                        + code
                        + "); the agent launch may find it still there",
                    cancellationToken: cancellationToken
                );
            }
        }
        else if (present.Status != 1)
        {
            await this._tools.WarnAsync(
                message: "Could not tell whether the pre-check container "
                    + container
                    + " is still there (pre-check exit "
                    + code
                    + "); leaving it alone",
                cancellationToken: cancellationToken
            );
        }
    }

    // The CLAUDE.md placeholder and the scratch directory, in XDG_RUNTIME_DIR (else /tmp)
    private TickPrecheckFiles MakeFiles()
    {
        string runtime = this._tools.Variable("XDG_RUNTIME_DIR") is { Length: > 0 } directory
            ? directory
            : Path.GetTempPath();
        string stem = Path.Combine(path1: runtime, path2: "orchestrator-precheck-" + Guid.NewGuid().ToString("N"));
        string claudeMd = stem + ".claude-md";
        string scratch = stem + ".claude-scratch";
        _ = this._tools.WriteText(path: claudeMd, content: PRECHECK_NOTE);
        _ = this._tools.WriteText(path: scratch + "/.keep", content: string.Empty);

        return new(ClaudeMd: claudeMd, Scratch: scratch);
    }

    private ValueTask<TickToolOutput> PodmanAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        return this._tools.ToolAsync(
            call: new(["podman", .. arguments]) { Quiet = true },
            cancellationToken: cancellationToken
        );
    }

    private static void AddEnvironment(List<string> arguments, string name, string value)
    {
        if (value.Length > 0)
        {
            arguments.AddRange(["--env", name + "=" + value]);
        }
    }

    // normalize_gh_host: the host lower-cased, api.github.com as github.com
    private static string NormalizeHost(string host)
    {
        string lower = host.ToLowerInvariant();

        return StringComparer.Ordinal.Equals(x: lower, y: "api.github.com") ? "github.com" : lower;
    }
}
