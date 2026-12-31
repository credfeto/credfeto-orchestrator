using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// run tick (slice 128 of 128 of #252): oneshot main() in the tool. The arguments checked as main checked them, the
// settings lib/globals set (TickSettings), the start-up checks run exec --start-up ran (StartUpChecks.RunTickAsync,
// in this process, oneshot not run), the .env's settings applied and its GH_* exports given to every command the tick
// runs, the work queue's answer read, then the loop (TickLoop) with the pieces the composition gives. The run's
// ssh-agent is stopped on every way out, as oneshot's EXIT trap stopped it. Returns main's exit status: 0, 1 for a die
// or after a pre-flight infra failure, and the start-up's own status when a check stopped the run
public sealed class TickRunner
{
    private const int DIE_STATUS = 1;

    private const string CGROUP_PARENT = "PODMAN_CGROUP_PARENT";

    private readonly Func<ulong?, ulong?, string?>? _childDefaults;
    private readonly ISelfTool? _self;
    private readonly Func<TickSettings, TickRunState, TickComponents> _components;
    private readonly Func<string, bool> _isExecutable;
    private readonly ITickLog _log;
    private readonly StartUpChecks _startUp;
    private readonly Func<StartUpValues, EnvSettings, ITickSteps> _steps;
    private readonly IStartUpTools _tools;
    private readonly Action<TickSettings, EnvSettings, string> _useEnvironment;
    private readonly Func<string, string?> _variable;

    public TickRunner(TickRunnerParts parts, Func<TickSettings, TickRunState, TickComponents> components)
    {
        this._startUp = parts.StartUp;
        this._tools = parts.Tools;
        this._log = parts.Log;
        this._variable = parts.Variable;
        this._isExecutable = parts.IsExecutable;
        this._steps = parts.Steps;
        this._useEnvironment = parts.UseEnvironment;
        this._components = components;
        this._childDefaults = parts.ChildDefaults;
        this._self = parts.Self;
    }

    public async ValueTask<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsLinux())
        {
            SelfCommands.Use(self: this._self, cancellationToken: cancellationToken);
        }

        TickCommand command = TickCommand.Parse(args);
        TickSettings initial = this.Settings(command: command, env: EnvSettings.None);
        StartUpValues values = Values(settings: initial, command: command, variable: this._variable);

        try
        {
            if (command.Problem is not null)
            {
                await this._log.DieAsync(message: command.Problem, cancellationToken: cancellationToken);

                return DIE_STATUS;
            }

            if (this._childDefaults?.Invoke(arg1: command.IgnoredSignals, arg2: command.OpenFiles) is { } problem)
            {
                await this._log.DieAsync(
                    message: "Cannot give the commands this tick runs the launcher's signals and limits: " + problem,
                    cancellationToken: cancellationToken
                );

                return DIE_STATUS;
            }

            return await this.TickAsync(command: command, values: values, cancellationToken: cancellationToken);
        }
        catch (TickDiedException died)
        {
            await this._log.DieAsync(message: died.Message, cancellationToken: cancellationToken);

            return DIE_STATUS;
        }
        finally
        {
            await this._startUp.StopSshAgentAsync(values: values, cancellationToken: cancellationToken);
        }
    }

    private async ValueTask<int> TickAsync(
        TickCommand command,
        StartUpValues values,
        CancellationToken cancellationToken
    )
    {
        StartUpOutcome outcome = await this._startUp.RunTickAsync(values: values, cancellationToken: cancellationToken);

        if (outcome.WorkQueue >= 0)
        {
            this._tools.CloseDescriptor(outcome.WorkQueue);
        }

        if (outcome.StopStatus is { } stopped)
        {
            return stopped;
        }

        TickSettings settings = this.Settings(command: command, env: outcome.Settings);
        string cgroupParent = Encoding.UTF8.GetString(outcome.CgroupParent.Span);
        this._useEnvironment(arg1: settings, arg2: outcome.Settings, arg3: cgroupParent);
        TickWorkList queue = TickWorkList.Read(outcome.WorkQueueAnswer)
            ?? throw new TickDiedException("Failed to read the work list from priorities");
        TickRunState run = new()
        {
            PodmanCgroupParent = cgroupParent,
            GhMe = Encoding.UTF8.GetString(outcome.Login.Span),
        };
        TickComponents components = this._components(arg1: settings, arg2: run);
        TickLoop loop = new(
            context: new(Settings: settings, Run: run, Owner: command.Owner, Variable: this._variable),
            parts: new(
                Board: components.Board,
                Notices: components.Notices,
                Blocked: components.Blocked,
                Checks: components.Checks,
                Steps: this._steps(arg1: values, arg2: outcome.Settings),
                Log: this._log
            )
        );

        return await loop.RunAsync(queue: queue, cancellationToken: cancellationToken);
    }

    private TickSettings Settings(TickCommand command, EnvSettings env)
    {
        return TickSettings.Load(
            variable: this._variable,
            baseDirectory: command.OneshotDirectory,
            checkoutDirectory: command.CheckoutDirectory,
            env: env,
            isExecutable: this._isExecutable
        );
    }

    // The environment bash gave the commands it ran after load_env_config and setup_cgroup_leaf: the .env's exports
    // (and what it emptied and unset), the cgroup parent, for the commands the tick runs and for this process's reads
    public static void UseEnvironment(TickSettings settings, EnvSettings env, string cgroupParent)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.WithAssignment(
            environment: ChildEnvironment.For(
                inherited: ProcessEnvironment.ReadOwn(),
                settings: env,
                commandPath: Encoding.UTF8.GetBytes(settings.OrchestratorCmd)
            ),
            name: CGROUP_PARENT,
            value: Encoding.UTF8.GetBytes(cgroupParent)
        );
        ProcessEnvironment.UseForTick(environment);

        foreach (EnvExport export in env.Exports)
        {
            Environment.SetEnvironmentVariable(
                variable: export.Name,
                value: Encoding.UTF8.GetString(export.Value.Span)
            );
        }

        Environment.SetEnvironmentVariable(variable: CGROUP_PARENT, value: cgroupParent);
    }

    // The start-up checks' values exec_oneshot_through_tool passed run exec --start-up, from the settings
    public static StartUpValues Values(TickSettings settings, TickCommand command, Func<string, string?> variable)
    {
        string? socket = variable("SSH_AUTH_SOCK");
        string envFile = settings.ConfigDirectory + "/orchestrator/.env";

        return new(
            Command: Encoding.UTF8.GetBytes(settings.OrchestratorCmd),
            EnvFile: Encoding.UTF8.GetBytes(envFile),
            OneshotDirectory: command.OneshotDirectory,
            CheckoutDirectory: command.CheckoutDirectory,
            OneshotDirectoryBytes: Encoding.UTF8.GetBytes(command.OneshotDirectory),
            CheckoutDirectoryBytes: Encoding.UTF8.GetBytes(command.CheckoutDirectory),
            User: Environment.UserName,
            StateDirectory: settings.OrchestratorStateDir,
            Owner: command.Owner,
            Path: variable("PATH"),
            Home: variable("HOME"),
            SshAuthSock: string.IsNullOrEmpty(socket) ? null : socket,
            ConfigDirectory: settings.ConfigDirectory,
            ConfigDirectoryBytes: Encoding.UTF8.GetBytes(settings.ConfigDirectory),
            SshAuthSockBytes: string.IsNullOrEmpty(socket) ? null : Encoding.UTF8.GetBytes(socket),
            BlockedSignals: 0,
            Work: settings.Work,
            RetentionDays: settings.SessionDenialsRetentionDays
        )
        {
            StatusUrl = Encoding.UTF8.GetBytes(settings.GithubStatusEndpoint),
            McpUrl = Encoding.UTF8.GetBytes(settings.OrchestratorCfwfMcpEndpoint),
            Components = Bytes(settings.GithubHealthComponents),
            SeriousImpacts = Bytes(settings.GithubHealthSeriousImpacts),
            OutageStatuses = Bytes(settings.GithubHealthOutageStatuses),
            LoginAttempts = settings.GhUserRetryAttempts,
            LoginDelay = settings.GhUserRetryDelaySecs,
            PrioritiesUrl = Encoding.UTF8.GetBytes(settings.PrioritiesEndpoint),
            PrioritiesAttempts = settings.PrioritiesFetchRetryAttempts,
            PrioritiesDelay = settings.PrioritiesFetchRetryDelaySecs,
        };
    }

    private static ReadOnlyMemory<byte>[] Bytes(IReadOnlyList<string> values)
    {
        return [.. values.Select(static value => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(value))];
    }
}
