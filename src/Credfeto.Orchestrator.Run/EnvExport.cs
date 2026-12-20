using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One line load_env_config applied: export "<Name>=<Value>", or a setting set to Value
[DebuggerDisplay("Name={Name}")]
public sealed record EnvExport(string Name, ReadOnlyMemory<byte> Value);
