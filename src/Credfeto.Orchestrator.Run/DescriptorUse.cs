namespace Credfeto.Orchestrator.Run;

// How a descriptor is open in this process (fcntl F_GETFD): not at all; without close-on-exec, which is how bash had it
// open and how a command bash ran would get it; or with close-on-exec, which only the .NET runtime's own are
public enum DescriptorUse
{
    CLOSED,
    INHERITED,
    RUNTIME,
}
