namespace Credfeto.Orchestrator.Run;

// Where a command the run starts for the child oneshot reads its stdin from, as bash set it up (slice 124 of ~128 of
// #252, ShellIo): this process's, /dev/null ("< /dev/null"), a pipe the run writes bytes to ("printf '%s' x | cmd") or
// a descriptor already open (a here-string, "cmd <<< text")
public enum ShellInput
{
    Inherit,
    Null,
    Bytes,
    Descriptor,
}
