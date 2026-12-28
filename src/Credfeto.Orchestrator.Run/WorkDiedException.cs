using System;

namespace Credfeto.Orchestrator.Run;

// A die the bash of oneshot's Work block met (slice 127 of 128 of #252): the step answers died with its message
public sealed class WorkDiedException : Exception
{
    public WorkDiedException()
        : this(string.Empty) { }

    public WorkDiedException(string message)
        : base(message) { }

    public WorkDiedException(string message, Exception innerException)
        : base(message: message, innerException: innerException) { }
}
