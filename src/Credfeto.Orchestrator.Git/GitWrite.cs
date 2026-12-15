namespace Credfeto.Orchestrator.Git;

// The lib/git writes the tool runs itself: every one, with no bash version since slice 94 of ~109
public enum GitWrite
{
    RESET_ORIGIN_REMOTE,
    FETCH_PRUNE,
    CHECKOUT_BRANCH,
    REBASE_ONTO,
    CHECKOUT_TRACKING_BRANCH,
    PUSH_WITH_LEASE,
    STASH_PUSH,
    STASH_DROP,
    CLONE,
    PULL_FAST_FORWARD,
    CLEAN_IGNORED,
    CHECKOUT_DETACHED,
    RESTORE_CHECKOUT,
}
