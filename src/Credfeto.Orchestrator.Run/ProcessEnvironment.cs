using System;
using System.Collections.Generic;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The bytes of this process's environment as it was exec'd (/proc/self/environ), each entry without its NUL; the
// runtime never changes that block. Empty when it cannot be read.
internal static class ProcessEnvironment
{
    private const string ENVIRON = "/proc/self/environ";

    public static IReadOnlyList<ReadOnlyMemory<byte>> ReadOwn()
    {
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
