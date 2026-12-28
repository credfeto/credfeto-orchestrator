using System;

namespace Credfeto.Orchestrator.Run;

// A die in a step of the tick (slice 128 of 128 of #252): pull_agent_image_once with no image and no cached one,
// ensure_agent_container_ready with a container it cannot take. The message is die's; the tick ends with it
public sealed class TickDiedException : Exception
{
    public TickDiedException()
        : this(string.Empty) { }

    public TickDiedException(string message)
        : base(message) { }

    public TickDiedException(string message, Exception innerException)
        : base(message: message, innerException: innerException) { }
}
