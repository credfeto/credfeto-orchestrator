using System;
using System.Collections.Generic;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The bytes of this process's environment as it was exec'd (/proc/self/environ), each entry without its NUL; the
// runtime never changes that block. Empty when it cannot be read. In the tool's run tick, the environment it set.
internal static class ProcessEnvironment
{
    private const string ENVIRON = "/proc/self/environ";

    // The environment the tool's run tick gives the commands it runs (slice 128 of 128 of #252), once its start-up read
    // the .env; null until then
    private static IReadOnlyList<ReadOnlyMemory<byte>>? _tick;

    // From now on, what ReadOwn gives: bash exported the .env's GH_* settings to every command it ran after them, and
    // the steps the tick runs in this process build their commands' environments from ReadOwn
    public static void UseForTick(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        _tick = environment;
    }

    public static IReadOnlyList<ReadOnlyMemory<byte>> ReadOwn()
    {
        if (_tick is not null)
        {
            return _tick;
        }

        if (!OperatingSystem.IsLinux())
        {
            return [];
        }

        byte[] block = UnixFiles.ReadAsCat(path: ENVIRON, failed: out bool failed);

        if (failed)
        {
            return [];
        }

        List<ReadOnlyMemory<byte>> entries = [];
        int start = 0;

        for (int i = 0; i < block.Length; ++i)
        {
            if (block[i] == 0)
            {
                entries.Add(block.AsMemory(start: start, length: i - start));
                start = i + 1;
            }
        }

        return entries;
    }
}
