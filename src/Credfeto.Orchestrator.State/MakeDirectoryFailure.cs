using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.State;

// Why mkdir -p failed (ShellSteps.MakeDirectoryParentsFailure): the path GNU mkdir's message names, the part the
// tool's own message names (the parent's name for a parent), the errno, and whether it was the stat of a last part that
// was there already ("cannot stat") rather than a mkdir ("cannot create directory")
[DebuggerDisplay("Error={Error}, Stat={Stat}")]
public sealed record MakeDirectoryFailure(ReadOnlyMemory<byte> Path, ReadOnlyMemory<byte> Shown, int Error, bool Stat)
{
    // What the tool's own mkdir -p message says after the directory
    public string Describe()
    {
        string why = OperatingSystem.IsLinux()
            ? UnixFiles.Describe(this.Error)
            : "errno " + this.Error.ToString(System.Globalization.CultureInfo.InvariantCulture);

        return (this.Stat ? "cannot stat '" : "cannot create directory '")
            + System.Text.Encoding.UTF8.GetString(this.Shown.Span)
            + "': "
            + why;
    }
}
