using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One export load_env_config made: export "<Name>=<Value>"
[DebuggerDisplay("Name={Name}")]
public sealed record EnvExport(string Name, ReadOnlyMemory<byte> Value);
