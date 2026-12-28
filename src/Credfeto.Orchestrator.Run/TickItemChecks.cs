using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The per-item checks of the tick (slice 128 of 128 of #252): preflight_failure_still_applies (lib/state, with
// pull_agent_image_once and current_agent_image_sha from lib/podman), get_trusted_logins (lib/github, the tool's
// discovery trusted-logins), pr_should_use_dependency_prompt (lib/github, TickDependencyPrompt) and
// prepare_precheck_section (lib/podman, TickItemChecks.Precheck)
public sealed partial class TickItemChecks : ITickItemChecks
{
    // The session answer's death notice kind and text (session_died_notice's fields 9 and 10)
    private const int DEATH_KIND = 9;

    private const int DEATH_TEXT = 10;

    private readonly ITickNotices _notices;
    private readonly TickRunState _run;
    private readonly TickSettings _settings;
    private readonly ITickTools _tools;
    private readonly Dictionary<string, string> _trustedLogins = [with(StringComparer.Ordinal)];

    public TickItemChecks(TickSettings settings, TickRunState run, ITickNotices notices, ITickTools tools)
    {
        this._settings = settings;
        this._run = run;
        this._notices = notices;
        this._tools = tools;
    }

    // Whether the item's pre-flight failure record has reached PREFLIGHT_FAILURES_BEFORE_SKIP while the agent image
    // (pulled first, once a run) and the head are the ones it failed on: the caller skips it without a launch. A record
    // for another image or head is cleared, with a line saying what moved, so the item is tried again. An image SHA the
    // tool gives no answer for is taken as the recorded one, with a warning, so a parked item stays parked
    public async ValueTask<bool> PreflightFailureStillAppliesAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string headSha,
        CancellationToken cancellationToken
    )
    {
        string recordFile = repository.SessionBaseDir + "/" + itemType + "_" + itemId + ".preflight-failure";

        if (!this._tools.IsFile(recordFile))
        {
            return false;
        }

        string[] record = TickWebhooks
            .FirstLine(this._tools.ReadText(recordFile))
            .Split(separator: [' ', '\t'], count: 3, options: StringSplitOptions.RemoveEmptyEntries);
        string recordedImage = record.Length > 0 ? record[0] : string.Empty;
        string recordedHead = record.Length > 1 ? record[1] : string.Empty;
        string recordedFailures = record.Length > 2 ? record[2].Trim() : string.Empty;
        string prefix = itemType + " #" + itemId + " in " + repository.RepoFull;

        await this.PullImageOnceAsync(repository: repository, itemType: itemType, itemId: itemId, cancellationToken);
        string? currentImage = await this.CurrentImageAsync(
            prefix: prefix,
            recordedImage: recordedImage,
            cancellationToken
        );

        if (currentImage is null)
        {
            return false;
        }

        string head = headSha.Length == 0 ? "-" : headSha;

        if (
            StringComparer.Ordinal.Equals(x: currentImage, y: recordedImage)
            && StringComparer.Ordinal.Equals(x: head, y: recordedHead)
        )
        {
            return TickNumbers.Count(recordedFailures) is { } failures
                && TickNumbers.Parse(this._settings.PreflightFailuresBeforeSkip) is { } limit
                && failures >= limit;
        }

        string moved = !StringComparer.Ordinal.Equals(x: currentImage, y: recordedImage)
            ? prefix
                + ": agent image is now "
                + currentImage
                + " (pre-flight failed on "
                + Or(recordedImage, "an unknown image")
                + ") - trying again"
            : prefix
                + ": checkout head is now "
                + Or(headSha, "unknown")
                + " (pre-flight failed on "
                + Or(recordedHead, "an unknown head")
                + ") - trying again";
        await this._tools.InfoAsync(message: moved, cancellationToken: cancellationToken);
        await this.ClearPreflightFailureAsync(repository: repository, item: (itemType, itemId), cancellationToken);

        return false;
    }

    // current_agent_image_sha: the image's SHA; null when the image has none (podman's 1); the recorded one, with a
    // warning, when the tool gives no answer or an empty one
    private async ValueTask<string?> CurrentImageAsync(
        string prefix,
        string recordedImage,
        CancellationToken cancellationToken
    )
    {
        TickToolOutput image = await this._tools.ToolAsync(
            call: new(["podman", "image-sha", "--image", this._settings.OrchestratorImage]) { Quiet = true },
            cancellationToken: cancellationToken
        );

        if (image.Status == 1)
        {
            return null;
        }

        if (image.Status == 0 && image.Trimmed.Length > 0)
        {
            return image.Trimmed;
        }

        await this._tools.WarnAsync(
            message: prefix + ": could not read the agent image's SHA - taking it as the one the pre-flight failed on",
            cancellationToken: cancellationToken
        );

        return recordedImage;
    }

    // clear_preflight_failure: state clear of the record; a record left behind can only keep the item parked until the
    // image or the head moves
    private async ValueTask ClearPreflightFailureAsync(
        TickRepository repository,
        (string Type, string Id) item,
        CancellationToken cancellationToken
    )
    {
        bool cleared = await TickState.WriteAsync(
            tools: this._tools,
            command: "clear",
            sessionDirectory: repository.SessionBaseDir,
            itemType: item.Type,
            itemId: item.Id,
            kind: "preflight-failure",
            cancellationToken: cancellationToken
        );

        if (!cleared)
        {
            await this._tools.WarnAsync(
                message: "Failed to remove the pre-flight failure record of "
                    + item.Type
                    + " #"
                    + item.Id
                    + " in "
                    + repository.RepoFull,
                cancellationToken: cancellationToken
            );
        }
    }

    // get_trusted_logins: the repository's trusted logins JSON, read once per repository a run; null (nothing kept)
    // when the read failed or gave nothing
    public async ValueTask<string?> TrustedLoginsAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        if (this._trustedLogins.TryGetValue(key: repository.RepoFull, value: out string? known))
        {
            this._run.TrustedLoginsJson = known;

            return known;
        }

        List<string> arguments =
        [
            "discovery",
            "trusted-logins",
            "--repo",
            repository.RepoFull,
            "--owner",
            repository.Owner,
            "--whitelist",
            this._settings.WhitelistedUsers,
            "--creator",
            this._settings.PrCreatorLogin,
        ];

        if (this._settings.TrustedApps.Length > 0)
        {
            arguments.AddRange(["--apps", this._settings.TrustedApps]);
        }

        arguments.AddRange([
            "--attempts",
            this._settings.GhCollaboratorsRetryAttempts,
            "--delay-secs",
            this._settings.GhCollaboratorsRetryDelaySecs,
        ]);
        TickToolOutput read = await this._tools.ToolAsync(
            call: new(arguments) { WithMcp = true },
            cancellationToken: cancellationToken
        );

        if (read.Status != 0 || read.Trimmed.Length == 0)
        {
            return null;
        }

        this._trustedLogins[repository.RepoFull] = read.Trimmed;
        this._run.TrustedLoginsJson = read.Trimmed;

        return read.Trimmed;
    }

    public bool ShouldUseDependencyPrompt(
        string dependencyBranch,
        IReadOnlyList<string> routing,
        string pullRequestJson,
        bool unaddressedComment
    )
    {
        return TickDependencyPrompt.Applies(
            dependencyBranch: dependencyBranch,
            routing: routing,
            pullRequestJson: pullRequestJson,
            unaddressedComment: unaddressedComment
        );
    }

    // pull_agent_image_once: ORCHESTRATOR_IMAGE pulled once a run (TickRunState.ImagePulledThisRun), the slow-pull
    // notice judged against the owner's earlier pulls before this one is recorded; a failed pull falls back to the
    // cached image, and with none the tick dies after the pull-failed notice
    public async ValueTask PullImageOnceAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        string image = this._settings.OrchestratorImage;

        if (this._run.ImagePulledThisRun)
        {
            await this._tools.InfoAsync(
                message: "Image " + image + " already pulled this run - not re-pulling",
                cancellationToken
            );

            return;
        }

        await this._tools.InfoAsync(
            message: "Pulling latest image " + image + "...",
            cancellationToken: cancellationToken
        );
        long started = this._tools.Now();
        TickToolOutput pulled = await this._tools.ToolAsync(
            call: new(["podman", "pull-image", "--image", image]),
            cancellationToken
        );

        if (pulled.Status == 0)
        {
            this._run.ImagePulledThisRun = true;
            await this.JudgePullDurationAsync(
                owner: repository.Owner,
                duration: this._tools.Now() - started,
                cancellationToken
            );

            return;
        }

        await this.PullFailedAsync(
            repository: repository,
            item: (itemType, itemId),
            status: pulled.Status,
            cancellationToken
        );
    }

    // A failed pull: the cached image when there is one, else the pull-failed notice and the end of the tick
    private async ValueTask PullFailedAsync(
        TickRepository repository,
        (string Type, string Id) item,
        int status,
        CancellationToken cancellationToken
    )
    {
        string image = this._settings.OrchestratorImage;

        if (status != 1)
        {
            await this._tools.WarnAsync(
                message: "podman pull-image failed (exit " + TickDiscord.Number(status) + "); the pull not done",
                cancellationToken: cancellationToken
            );
        }

        TickToolOutput cached = await this._tools.ToolAsync(
            call: new(["podman", "image-exists", "--image", image]),
            cancellationToken
        );

        if (cached.Status == 0)
        {
            await this._tools.WarnAsync(
                message: "Failed to pull " + image + " - falling back to the cached local image",
                cancellationToken
            );

            return;
        }

        string failed = "Failed to pull " + image + " and no cached local image is available";
        await this.DeathNoticeAsync(
            repository: repository,
            item: item,
            kind: "pull-failed",
            text: failed,
            cancellationToken: cancellationToken
        );

        throw new TickDiedException(failed);
    }

    // pull_duration_exceeds_baseline before record_pull_duration (lib/state)
    private async ValueTask JudgePullDurationAsync(string owner, long duration, CancellationToken cancellationToken)
    {
        string stateDirectory = this._settings.OrchestratorStateDir;
        TickToolOutput baseline = await this._tools.ToolAsync(
            call: new([
                "state",
                "pull-duration-baseline",
                "--state-dir",
                stateDirectory,
                "--owner",
                owner,
                "--min-samples",
                this._settings.PullDurationMinSamples,
            ]),
            cancellationToken: cancellationToken
        );

        if (
            baseline.Status == 0
            && TickNumbers.Count(baseline.Trimmed) is { } median
            && median > 0
            && TickNumbers.Parse(this._settings.PullDurationThresholdMultiplier) is { } multiplier
            && duration > median * multiplier
        )
        {
            await this._notices.SlowPullAsync(
                owner: owner,
                seconds: TickDiscord.Number(duration),
                baseline: TickDiscord.Number(median),
                cancellationToken: cancellationToken
            );
        }

        TickToolOutput recorded = await this._tools.ToolAsync(
            call: new([
                "state",
                "record-pull-duration",
                "--state-dir",
                stateDirectory,
                "--owner",
                owner,
                "--duration",
                TickDiscord.Number(duration),
                "--history-size",
                this._settings.PullDurationHistorySize,
            ]),
            cancellationToken: cancellationToken
        );

        if (recorded.Status != 0)
        {
            throw new TickDiedException(
                "Failed to write pull-duration file: " + stateDirectory + "/" + owner + "/pull-durations"
            );
        }
    }

    // The notice session_died_notice sends before a death of this kind (claude-error or pull-failed), through the
    // answer fields it reads
    private ValueTask DeathNoticeAsync(
        TickRepository repository,
        (string Type, string Id) item,
        string kind,
        string text,
        CancellationToken cancellationToken
    )
    {
        string[] fields = new string[SessionAnswer.FieldCount];
        Array.Fill(array: fields, value: string.Empty);
        fields[DEATH_KIND] = kind;
        fields[DEATH_TEXT] = text;

        return this._notices.SessionDiedAsync(
            repository: repository,
            itemType: item.Type,
            itemId: item.Id,
            fields: fields,
            cancellationToken: cancellationToken
        );
    }

    private static string Or(string value, string fallback)
    {
        return value.Length == 0 ? fallback : value;
    }
}
