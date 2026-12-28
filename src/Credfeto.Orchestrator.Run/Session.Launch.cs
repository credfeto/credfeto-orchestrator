using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// ensure_agent_container_ready and pull_agent_image_once (slice 127 of 128 of #252): a leftover container from an
// earlier run removed when it is not running (the launch stopped when it is, or when the tool cannot say), dangling
// images, idle transcripts and CodeGraph indexes pruned, and the agent image pulled once per oneshot run, falling back
// to the cached image when a pull fails
public sealed partial class Session
{
    private void EnsureContainerReady(SessionState state, string container)
    {
        SessionOutput exists = this.PodmanAnswer(
            state: state,
            arguments: ["container-exists", "--name", container],
            quiet: true
        )
            ?? throw DiesWithError(
                state: state,
                message: "Could not tell whether container " + container + " already exists - not launching"
            );

        if (exists.Status == 0)
        {
            this.RemoveLeftover(state: state, container: container);
        }

        this.PruneImages(state);
        this.PruneIdleItemDirectories(
            state: state,
            root: "transcripts",
            noun: "transcripts",
            adjective: "transcript",
            directoryTimeCounts: false
        );
        this.PruneIdleItemDirectories(
            state: state,
            root: "codegraph",
            noun: "CodeGraph index files",
            adjective: "CodeGraph index",
            directoryTimeCounts: true
        );
        this.PullImageOnce(state);
    }

    private void RemoveLeftover(SessionState state, string container)
    {
        SessionOutput running = this.PodmanAnswer(
            state: state,
            arguments: ["container-running", "--name", container],
            quiet: true
        )
            ?? throw DiesWithError(
                state: state,
                message: "Container "
                    + container
                    + " already exists and whether it is running could not be read - not removing it"
            );

        if (running.Status == 0)
        {
            throw DiesWithError(
                state: state,
                message: "Container " + container + " already exists and is running - remove it manually before running"
            );
        }

        this._tools.Warn("Removing leftover (non-running) container " + container + " from a previous run");

        if (
            this.PodmanDid(state: state, arguments: ["remove-container", "--name", container], what: "the removal") != 0
        )
        {
            throw DiesWithError(state: state, message: "Failed to remove leftover container " + container);
        }
    }

    private void PullImageOnce(SessionState state)
    {
        string image = state.Request.Text("ORCHESTRATOR_IMAGE");

        if (state.Pulled)
        {
            this.Note("Image " + image + " already pulled this run - not re-pulling");

            return;
        }

        this.Note("Pulling latest image " + image + "...");
        long started = this._tools.Now().ToUnixTimeSeconds();

        if (this.PodmanDid(state: state, arguments: ["pull-image", "--image", image], what: "the pull") == 0)
        {
            state.Pulled = true;
            long duration = this._tools.Now().ToUnixTimeSeconds() - started;
            this.JudgePullDuration(state: state, duration: duration);

            return;
        }

        SessionOutput? cached = this.PodmanAnswer(
            state: state,
            arguments: ["image-exists", "--image", image],
            quiet: false
        );

        if (cached is not null)
        {
            this._tools.Output(cached.Output.Span);
        }

        if (cached is { Status: 0 })
        {
            this._tools.Warn("Failed to pull " + image + " - falling back to the cached local image");

            return;
        }

        string failed = "Failed to pull " + image + " and no cached local image is available";

        throw Dies(state: state, message: failed, noticeKind: "pull-failed", noticeText: failed);
    }

    // pull_duration_exceeds_baseline before record_pull_duration: the slow-pull notice when this pull took more than
    // the threshold times the owner's median, judged against earlier pulls only
    private void JudgePullDuration(SessionState state, long duration)
    {
        SessionRequest request = state.Request;
        string stateDirectory = request.Text("ORCHESTRATOR_STATE_DIR");
        SessionOutput? baseline = this.StateRead(
            state: state,
            arguments:
            [
                "pull-duration-baseline",
                "--state-dir",
                stateDirectory,
                "--owner",
                request.Owner,
                "--min-samples",
                request.Text("PULL_DURATION_MIN_SAMPLES"),
            ]
        );

        if (
            baseline is { Status: 0 }
            && long.TryParse(
                s: baseline.Trimmed,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out long median
            )
            && median > 0
            && duration > median * request.Number("PULL_DURATION_THRESHOLD_MULTIPLIER")
        )
        {
            state.Answer.PullDuration = Text(duration);
            state.Answer.PullBaseline = Text(median);
        }

        bool recorded = this.StateWrite(
            state: state,
            arguments:
            [
                "record-pull-duration",
                "--state-dir",
                stateDirectory,
                "--owner",
                request.Owner,
                "--duration",
                Text(duration),
                "--history-size",
                request.Text("PULL_DURATION_HISTORY_SIZE"),
            ]
        );

        if (!recorded)
        {
            throw new SessionDiedException(
                "Failed to write pull-duration file: " + stateDirectory + "/" + request.Owner + "/pull-durations"
            );
        }
    }

    // prune_idle_item_dirs: every per-item directory under the root idle for longer than the retention removed, then
    // every link whose target is gone
    private void PruneIdleItemDirectories(
        SessionState state,
        string root,
        string noun,
        string adjective,
        bool directoryTimeCounts
    )
    {
        string directory = state.Request.Text("SESSION_BASE_DIR") + "/" + root;

        if (this._tools.Kind(path: directory, follow: true) != SessionPathKind.Directory)
        {
            return;
        }

        int minutes = state.Request.Number("TRANSCRIPT_ITEM_RETENTION_DAYS") * 1440;
        System.Collections.Generic.IReadOnlyList<string> entries = this._tools.Entries(directory) ?? [];

        foreach (string entry in entries)
        {
            this.PruneEntry(entry: entry, minutes: minutes, noun: noun, directoryTimeCounts: directoryTimeCounts);
        }

        foreach (string entry in this._tools.Entries(directory) ?? [])
        {
            if (
                this._tools.Kind(path: entry, follow: false) == SessionPathKind.DanglingLink
                && !this._tools.Delete(entry)
            )
            {
                this._tools.Warn(
                    "Failed to remove " + adjective + " link at " + entry + " - will retry on the next launch"
                );
            }
        }
    }

    private void PruneEntry(string entry, int minutes, string noun, bool directoryTimeCounts)
    {
        if (this._tools.Kind(path: entry, follow: false) != SessionPathKind.Directory)
        {
            return;
        }

        bool? idle = this._tools.Idle(directory: entry, minutes: minutes, directoryTimeCounts: directoryTimeCounts);

        if (idle is null)
        {
            this._tools.Warn(
                "Failed to read " + noun + " at " + entry + " to check their age - keeping them until the next launch"
            );

            return;
        }

        if (idle.Value && !this._tools.DeleteTree(entry))
        {
            this._tools.Warn("Failed to purge " + noun + " at " + entry + " - will retry on the next launch");
        }
    }
}
