using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// How the work queue step ended (WorkQueueStep, slice 116 of ~122): StopStatus the status the run ends with when it
// stopped the run (1: main died, or bash's arithmetic on a notice's recorded time ended it), null when the queue was
// read; then Login the GitHub login after the step (read_work_queue asks for it again when it was still empty), and
// Descriptor the descriptor holding the work-queue answer for the oneshot run exec runs, and (slice 118 of ~123)
// ItemCount the number of items the answer holds, the count that oneshot's loop runs over (0 when the queue was not read)
[DebuggerDisplay("StopStatus={StopStatus}, Descriptor={Descriptor}, ItemCount={ItemCount}")]
public sealed record WorkQueueOutcome(int? StopStatus, ReadOnlyMemory<byte> Login, int Descriptor)
{
    public int ItemCount { get; init; }

    // The answer's records when the queue was read (slice 128 of 128 of #252), which the tool's run tick takes
    public IReadOnlyList<byte[]> Answer { get; init; } = [];

    public static WorkQueueOutcome Stopped(int status)
    {
        return new(StopStatus: status, Login: ReadOnlyMemory<byte>.Empty, Descriptor: -1);
    }

    public static WorkQueueOutcome Passed(ReadOnlyMemory<byte> login, int descriptor)
    {
        return new(StopStatus: null, Login: login, Descriptor: descriptor);
    }
}
