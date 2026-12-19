using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.Run;

// bash's [ -t N ]: whether a descriptor is a terminal, which decides whether lib/core's info, warn and die colour their
// mark
[SupportedOSPlatform("linux")]
internal static class Terminal
{
    public const int OUTPUT = 1;

    public const int ERROR = 2;

    public static bool Is(int descriptor)
    {
        return NativeMethods.IsTerminal(descriptor) == 1;
    }
}
