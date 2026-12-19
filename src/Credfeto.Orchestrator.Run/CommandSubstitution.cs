using System;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// What bash's $(...) makes of a command's stdout: every NUL byte dropped and the trailing newlines removed
internal static class CommandSubstitution
{
    public static byte[] Text(ReadOnlySpan<byte> output)
    {
        byte[] kept = [.. output.ToArray().Where(static b => b != 0)];
        int length = kept.Length;

        while (length > 0 && kept[length - 1] == (byte)'\n')
        {
            --length;
        }

        return kept[..length];
    }
}
