namespace Credfeto.Orchestrator.Podman;

// The lib/podman writes the tool runs itself (ORCHESTRATOR_DOTNET_PODMAN_WRITES)
public enum PodmanWrite
{
    REMOVE_CONTAINER,
    PULL_IMAGE,
    PRUNE_IMAGES,
    REMOVE_SECRETS,
    CREATE_SECRET,
    RUN_CONTAINER,
}
