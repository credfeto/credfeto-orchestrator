namespace Credfeto.Orchestrator.Run;

// What is at a path Session checks (slice 127 of 128 of #252), as test -e, -f, -d, -S and -L tell it
public enum SessionPathKind
{
    Missing,
    File,
    Directory,
    Socket,
    Other,
    Link,
    DanglingLink,
}
