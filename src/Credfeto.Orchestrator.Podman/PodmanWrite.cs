namespace Credfeto.Orchestrator.Podman;

// The lib/podman writes the tool runs itself: every one, with no bash version since slice 95 of ~109
public enum PodmanWrite
{
    REMOVE_CONTAINER,
    PULL_IMAGE,
    PRUNE_IMAGES,
    REMOVE_SECRETS,
    CREATE_SECRET,
    RUN_CONTAINER,
}
