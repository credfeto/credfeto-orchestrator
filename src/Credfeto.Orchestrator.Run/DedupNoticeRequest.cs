using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One notice DedupNotice sends: the payload kind and its options (each "--name" then the value's bytes), the name the
// payload-failure warning gives it, and the dedup state file
[DebuggerDisplay("Kind={Kind}, StateFile={StateFile}")]
public sealed record DedupNoticeRequest(
    StartUpValues Values,
    EnvSettings Settings,
    string StateFile,
    string Kind,
    string Name,
    IReadOnlyList<ReadOnlyMemory<byte>> Options
);
