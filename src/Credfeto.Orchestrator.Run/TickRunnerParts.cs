using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What run tick's runner works with (slice 128 of 128 of #252): the start-up checks and their tools, the log, the
// process environment's variables, the executable-file test lib/globals' tool probe uses, the in-process steps for the
// start-up's values and .env settings, and how the .env's exports reach the commands the tick runs
[DebuggerDisplay("StartUp={StartUp}")]
public sealed record TickRunnerParts(
    StartUpChecks StartUp,
    IStartUpTools Tools,
    ITickLog Log,
    Func<string, string?> Variable,
    Func<string, bool> IsExecutable,
    Func<StartUpValues, EnvSettings, ITickSteps> Steps,
    Action<TickSettings, EnvSettings, string> UseEnvironment
);
