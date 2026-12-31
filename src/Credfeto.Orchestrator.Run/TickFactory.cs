using System;
using System.IO;
using System.Runtime.Versioning;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// run tick's composition root (slice 128 of 128 of #252): the start-up checks and their tools, the log, the in-process
// steps, and the contract pieces (Components), built from the tick's settings (with the .env applied) and its run-wide
// state once the start-up has passed
[SupportedOSPlatform("linux")]
public static class TickFactory
{
    public static TickRunner Create()
    {
        return Create(self: null);
    }

    // self runs the tool's own commands in this process for the tick's steps that ran the tool (slice 133 of 140)
    public static TickRunner Create(ISelfTool? self)
    {
        Stream output = Console.OpenStandardOutput();
        Stream error = Console.OpenStandardError();
        bool outputIsTerminal = Terminal.Is(Terminal.OUTPUT);
        BashLog log = new(
            output: output,
            outputIsTerminal: outputIsTerminal,
            error: error,
            errorIsTerminal: Terminal.Is(Terminal.ERROR)
        );
        StartUpTools tools = new(
            getVariable: Environment.GetEnvironmentVariable,
            environment: ProcessEnvironment.ReadOwn,
            error: Console.Error
        );
        GitHubSteps gitHub = new(tools: tools, log: log);

        return new(
            parts: new(
                StartUp: new(tools: tools, log: log),
                Tools: tools,
                Log: new TickLog(log: log, output: output, outputIsTerminal: outputIsTerminal),
                Variable: Environment.GetEnvironmentVariable,
                IsExecutable: TickSettings.IsExecutableFile,
                Steps: (values, settings) =>
                    new TickSteps(
                        resolveLogin: async cancellationToken =>
                            Encoding.UTF8.GetString(
                                await gitHub.ResolveLoginAsync(
                                    values: values,
                                    settings: settings,
                                    cancellationToken: cancellationToken
                                )
                            ),
                        time: TimeProvider.System
                    ),
                UseEnvironment: TickRunner.UseEnvironment
            )
            {
                ChildDefaults = ChildDefaults.Apply,
                Self = self,
            },
            components: (settings, run) => Components(settings: settings, run: run, log: log, self: self)
        );
    }

    // The contract pieces: agent B's Workflow board, and agent C's notices, Blocked writes and per-item checks, all
    // through the one ITickTools seam over the tool's own reads, gh, git, the webhooks and the files
    private static TickComponents Components(TickSettings settings, TickRunState run, IBashLog log, ISelfTool? self)
    {
        TickTools tools = new(settings: settings, log: log, time: TimeProvider.System, self: self);
        TickWorkflowBoard board = new(
            tools: new TickBoardTools(settings: settings, time: TimeProvider.System),
            settings: settings
        );
        TickNotices notices = new(settings: settings, board: board, tools: tools);

        return new(
            Board: board,
            Notices: notices,
            Blocked: new TickBlocked(settings: settings, notices: notices, tools: tools),
            Checks: new TickItemChecks(settings: settings, run: run, notices: notices, tools: tools)
        );
    }
}
