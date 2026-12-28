using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Prompts;

namespace Credfeto.Orchestrator.Run;

// prepare_precheck_section and ensure_precheck_result (lib/podman), with lib/state's precheck_cache_file_path,
// load_precheck_result and save_precheck_result: the result for the SHA is reused when the cache holds it; otherwise
// the clean checkout is put at the SHA (detached), pre-commit-check runs in the agent image (TickItemChecks.Container)
// and the checkout is put back. pass, fail and timeout are cached with the log and, for the last two, the prompt
// summary; error is not, so the next session tries again. The prompt section comes from PrecheckSectionBuilder. Off
// (PRECHECK_TIMEOUT_MINUTES not above 0) or with no SHA, the section is empty
public sealed partial class TickItemChecks
{
    private const string PASS = "pass";

    private const string FAIL = "fail";

    private const string TIMEOUT = "timeout";

    private IPromptBuilder? _prompts;

    public async ValueTask<TickPrecheck> PrecheckAsync(
        TickRepository repository,
        string kind,
        string key,
        string sha,
        string itemType,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        TickPrecheck none = new(Section: string.Empty, SessionLog: string.Empty, RestoreFailed: false);

        if (TickNumbers.Parse(this._settings.PrecheckTimeoutMinutes) is not > 0 || sha.Length == 0)
        {
            return none;
        }

        TickPrecheckRun run = new(repository: repository, key: key, sha: sha, itemType: itemType, itemId: itemId);
        await this.EnsureResultAsync(run: run, cancellationToken: cancellationToken);

        string cacheFile = CacheFile(run);
        string summary = string.Empty;
        string containerLog = string.Empty;
        string sessionLog = string.Empty;

        if (IsResult(run.Status))
        {
            if (this._tools.IsFile(cacheFile + ".log"))
            {
                sessionLog = cacheFile + ".log";
                containerLog = this._settings.PrecheckContainerLog;
            }

            if (!StringComparer.Ordinal.Equals(x: run.Status, y: PASS))
            {
                summary = (this._tools.ReadText(cacheFile + ".summary") ?? string.Empty).TrimEnd('\n');
            }
        }

        string section = await this.SectionAsync(
            new(
                SummaryLines: this._settings.PrecheckSummaryLines,
                TimeoutMinutes: this._settings.PrecheckTimeoutMinutes,
                Kind: kind,
                Sha: sha,
                Status: run.Status,
                Summary: summary,
                Error: run.Error,
                ContainerLog: containerLog
            ),
            cancellationToken
        );

        return new(Section: section, SessionLog: sessionLog, RestoreFailed: run.RestoreFailed);
    }

    // ensure_precheck_result: the cached status, or the check run on the SHA and its result cached
    private async ValueTask EnsureResultAsync(TickPrecheckRun run, CancellationToken cancellationToken)
    {
        string? cached = await this.CachedAsync(run: run, cancellationToken: cancellationToken);

        if (cached is not null)
        {
            await this._tools.InfoAsync(
                message: "pre-commit-check result for "
                    + run.Key
                    + " at "
                    + run.Sha
                    + " is cached ("
                    + cached
                    + "), not running it again",
                cancellationToken: cancellationToken
            );
            run.Status = cached;

            return;
        }

        string logTemporary = CacheFile(run) + ".log.tmp";
        await this.CheckOnShaAsync(run: run, log: logTemporary, cancellationToken: cancellationToken);
        await this.CacheAsync(run: run, log: logTemporary, cancellationToken: cancellationToken);
        await this.ReportAsync(run: run, cancellationToken: cancellationToken);
    }

    // load_precheck_result: the status recorded for exactly this SHA, or null (none, another SHA, or no answer)
    private async ValueTask<string?> CachedAsync(TickPrecheckRun run, CancellationToken cancellationToken)
    {
        TickToolOutput read = await this._tools.ToolAsync(
            call: new([
                "state",
                "precheck-result",
                "--session-dir",
                run.Repository.SessionBaseDir,
                "--key",
                run.Key,
                "--sha",
                run.Sha,
                "--ctype",
                TickState.CharacterType(this._tools),
                "--collate",
                TickState.Collation(this._tools),
            ]),
            cancellationToken: cancellationToken
        );

        return read.Status == 0 && read.Trimmed.Length > 0 ? read.Trimmed : null;
    }

    // The clean checkout put at the SHA, the check run, the checkout put back; any step that fails is the error
    private async ValueTask CheckOnShaAsync(TickPrecheckRun run, string log, CancellationToken cancellationToken)
    {
        string workDir = run.Repository.RepoWorkDir;
        string? problem = await this.CloneProblemAsync(workDir: workDir, sha: run.Sha, cancellationToken);

        if (problem is not null)
        {
            run.Fail(problem);

            return;
        }

        TickToolOutput branch = await this.GitAsync(
            workDir: workDir,
            ["symbolic-ref", "-q", "--short", "HEAD"],
            cancellationToken
        );
        TickToolOutput head =
            branch.Status == 0
                ? branch
                : await this.GitAsync(workDir: workDir, ["rev-parse", "HEAD"], cancellationToken);
        string originalRef = head.Trimmed;
        TickToolOutput detached = await this._tools.ToolAsync(
            call: new(["git", "checkout-detached", "--repo", workDir, "--commit", run.Sha]),
            cancellationToken: cancellationToken
        );

        if (detached.Status != 0)
        {
            run.Fail("commit " + run.Sha + " could not be checked out");

            return;
        }

        await this.RunPrecheckAsync(run: run, log: log, cancellationToken: cancellationToken);
        TickToolOutput restored = await this._tools.ToolAsync(
            call: new(["git", "restore-checkout", "--repo", workDir, "--ref", originalRef]),
            cancellationToken: cancellationToken
        );

        if (restored.Status != 0)
        {
            await this._tools.WarnAsync(
                message: "Failed to return " + run.Repository.RepoFull + " to " + originalRef + " after the pre-check",
                cancellationToken: cancellationToken
            );
            run.RestoreFailed = true;
        }
    }

    // Why the clone cannot take the check at the SHA: the commit missing or changes not committed; null when it can
    private async ValueTask<string?> CloneProblemAsync(string workDir, string sha, CancellationToken cancellationToken)
    {
        TickToolOutput commit = await this.GitAsync(
            workDir: workDir,
            ["cat-file", "-e", sha + "^{commit}"],
            cancellationToken
        );

        if (commit.Status != 0)
        {
            return "commit " + sha + " is not in the orchestrator's clone";
        }

        TickToolOutput status = await this.GitAsync(
            workDir: workDir,
            ["status", "--porcelain", "--untracked-files=no"],
            cancellationToken
        );

        return status.Output.Length > 0 ? "the orchestrator's clone has uncommitted changes" : null;
    }

    // pass, fail and timeout kept with their log and summary, then recorded; anything else leaves no record
    private async ValueTask CacheAsync(TickPrecheckRun run, string log, CancellationToken cancellationToken)
    {
        string cacheFile = CacheFile(run);

        if (!IsResult(run.Status))
        {
            _ = this._tools.Delete(log);

            return;
        }

        string text = this._tools.ReadText(log) ?? string.Empty;
        int lines = (int)(TickNumbers.Parse(this._settings.PrecheckSummaryLines) ?? 1);
        int hooks = (int)(TickNumbers.Parse(this._settings.PrecheckSummaryMaxHooks) ?? 1);
        string summary = run.Status switch
        {
            FAIL => PrecheckLog.Summarise(log: text, maxLines: lines, maxHooks: hooks)
                ?? PrecheckLog.Tail(log: text, maxLines: lines),
            TIMEOUT => PrecheckLog.Tail(log: text, maxLines: lines),
            _ => string.Empty,
        };
        _ = this._tools.WriteText(path: cacheFile + ".summary", content: summary);
        _ = this._tools.Move(source: log, destination: cacheFile + ".log");
        TickToolOutput saved = await this._tools.ToolAsync(
            call: new([
                "state",
                "save-precheck-result",
                "--session-dir",
                run.Repository.SessionBaseDir,
                "--key",
                run.Key,
                "--sha",
                run.Sha,
                "--status",
                run.Status,
            ])
            {
                Input = string.Empty,
            },
            cancellationToken: cancellationToken
        );

        if (saved.Status != 0)
        {
            await this._tools.WarnAsync(
                message: "Failed to cache the pre-check result for "
                    + run.Key
                    + " at "
                    + run.Sha
                    + "; the next session on it runs the check again",
                cancellationToken: cancellationToken
            );
        }
    }

    private ValueTask ReportAsync(TickPrecheckRun run, CancellationToken cancellationToken)
    {
        string at = run.Key + " at " + run.Sha;

        return run.Status switch
        {
            PASS => this._tools.InfoAsync(
                message: "pre-commit-check passed for " + at,
                cancellationToken: cancellationToken
            ),
            FAIL => this._tools.WarnAsync(
                message: "pre-commit-check failed for " + at + "; the session prompt lists the failing hooks",
                cancellationToken: cancellationToken
            ),
            TIMEOUT => this._tools.WarnAsync(
                message: "pre-commit-check timed out after "
                    + this._settings.PrecheckTimeoutMinutes
                    + " minutes for "
                    + at
                    + "; the session carries on without a result",
                cancellationToken: cancellationToken
            ),
            _ => this._tools.WarnAsync(
                message: "pre-commit-check could not run for "
                    + at
                    + ": "
                    + run.Error
                    + "; the session carries on without a result",
                cancellationToken: cancellationToken
            ),
        };
    }

    // build_precheck_section; empty, with a warning, when the templates cannot build it
    private async ValueTask<string> SectionAsync(PrecheckSectionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            this._prompts ??= new PromptBuilder(await PromptTemplateSet.LoadAsync(cancellationToken));

            return this._prompts.PrecheckSection(request);
        }
        catch (PromptException exception)
        {
            await this._tools.WarnAsync(
                message: "Could not build the pre-check prompt section: " + exception.Message,
                cancellationToken: cancellationToken
            );

            return string.Empty;
        }
    }

    private ValueTask<TickToolOutput> GitAsync(
        string workDir,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        return this._tools.CommandAsync(
            program: "git",
            arguments: ["-C", workDir, .. arguments],
            cancellationToken: cancellationToken
        );
    }

    // A status the cache keeps: pass, fail or timeout
    private static bool IsResult(string status)
    {
        return StringComparer.Ordinal.Equals(x: status, y: PASS)
            || StringComparer.Ordinal.Equals(x: status, y: FAIL)
            || StringComparer.Ordinal.Equals(x: status, y: TIMEOUT);
    }

    // precheck_cache_file_path: <session dir>/<key>.precheck
    private static string CacheFile(TickPrecheckRun run)
    {
        return run.Repository.SessionBaseDir + "/" + run.Key + ".precheck";
    }
}
